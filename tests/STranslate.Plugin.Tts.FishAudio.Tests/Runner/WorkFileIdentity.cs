using System.Security.Cryptography;
using System.Text;

// The content digest always covers the file as stored. The Git object ID
// is computed separately for comparison with a SHA-1 or SHA-256 index.
internal sealed record WorkFileIdentity(string Sha256, string Comparison)
{
    internal static async Task<WorkFileIdentity> ReadAsync(Stream input, string? indexId, bool allowCrLf,
        CancellationToken cancellation)
    {
        if (input.Position != 0 || indexId is { Length: not (40 or 64) }) throw new InvalidDataException();
        var length = input.Length;
        var buffer = new byte[65536];
        using var raw = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var blob = indexId is null ? null : GitBlob(indexId.Length, length);
        var pairs = 0L;
        var binary = false;
        var previous = -1;
        int size;
        while ((size = await input.ReadAsync(buffer, cancellation)) != 0)
        {
            raw.AppendData(buffer, 0, size);
            blob?.AppendData(buffer, 0, size);
            if (!allowCrLf || indexId is null) continue;
            for (var i = 0; i < size; i++)
            {
                var value = buffer[i];
                if (value == 0) binary = true;
                if (previous == '\r' && value == '\n') pairs++;
                previous = value;
            }
        }
        if (input.Position != length || input.Length != length) throw new InvalidDataException();
        var sha = Convert.ToHexStringLower(raw.GetHashAndReset());
        if (blob is null) return new(sha, "untracked");
        if (Convert.ToHexStringLower(blob.GetHashAndReset()) == indexId) return new(sha, "equal");
        if (!allowCrLf || binary || pairs == 0) return new(sha, "different");

        // Check for a physical CRLF checkout of an LF index entry. Retain the
        // raw-byte digest even when the only difference is the line endings.
        input.Position = 0;
        using var lf = GitBlob(indexId!.Length, length - pairs);
        var pending = false;
        var converted = new byte[buffer.Length + 1];
        while ((size = await input.ReadAsync(buffer, cancellation)) != 0)
        {
            var count = 0;
            for (var i = 0; i < size; i++)
            {
                var value = buffer[i];
                if (pending && value != '\n') converted[count++] = (byte)'\r';
                pending = value == '\r';
                if (!pending) converted[count++] = value;
            }
            lf.AppendData(converted, 0, count);
        }
        if (pending) lf.AppendData(new byte[] { (byte)'\r' });
        if (input.Position != length || input.Length != length) throw new InvalidDataException();
        return new(sha, Convert.ToHexStringLower(lf.GetHashAndReset()) == indexId ? "crlf" : "different");
    }

    private static IncrementalHash GitBlob(int idLength, long length)
    {
        // SHA-1 here represents the repository's legacy object format only.
        var hash = IncrementalHash.CreateHash(idLength == 40 ? HashAlgorithmName.SHA1 : HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.ASCII.GetBytes(FormattableString.Invariant($"blob {length}\0")));
        return hash;
    }
}

internal sealed class WorkFileLookup(string root)
{
    private readonly Dictionary<string, Dictionary<string, FileSystemInfo>> children = new(StringComparer.Ordinal);

    private static readonly string[] Devices = ["CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$"];

    internal static bool IsDeviceName(string stem) =>
        Devices.Contains(stem, StringComparer.OrdinalIgnoreCase) ||
        stem.Length == 4 && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
            stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) && "0123456789¹²³".Contains(stem[3]);

    internal static void Validate(string path)
    {
        if (!ProjectInputManifest.SafeName(path) || path.Split('/').Any(part =>
            part.EndsWith('.') || part.EndsWith(' ') || part.Equals(".git", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException();
    }

    // Check actual casing and each ancestor before opening a working file.
    // Access failures must not masquerade as deletions.
    internal FileInfo? Find(string path)
    {
        Validate(path);
        var current = new DirectoryInfo(root);
        var parts = path.Split('/');
        for (var i = 0; i < parts.Length; i++)
        {
            if (current.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new InvalidDataException();
            if (!children.TryGetValue(current.FullName, out var names))
            {
                names = current.EnumerateFileSystemInfos().ToDictionary(item => item.Name, StringComparer.OrdinalIgnoreCase);
                children.Add(current.FullName, names);
            }
            if (!names.TryGetValue(parts[i], out var child)) return null;
            if (child.Name != parts[i] || child.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException();
            if (i == parts.Length - 1) return child as FileInfo;
            if (child is not DirectoryInfo directory) return null;
            current = directory;
        }
        throw new InvalidDataException();
    }
}
