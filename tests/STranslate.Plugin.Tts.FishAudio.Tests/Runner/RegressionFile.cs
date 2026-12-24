using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

internal static class RegressionFile
{
    private static readonly string[] Devices = ["CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$"];

    internal static bool IsDeviceName(string stem) =>
        Devices.Contains(stem, StringComparer.OrdinalIgnoreCase) ||
        stem.Length == 4 && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
            stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) && "0123456789¹²³".Contains(stem[3]);

    internal static bool IsDigest(string value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigitLower);

    internal static IEnumerable<string> Fields(byte[] raw)
    {
        var parts = new UTF8Encoding(false, true).GetString(raw).Split('\0');
        if (parts[^1].Length != 0 || parts.SkipLast(1).Any(part => part.Length == 0)) throw new InvalidDataException();
        return parts.SkipLast(1);
    }

    private static void Validate(string path)
    {
        if (path.Contains('\\') || path.Contains(':') || path.Any(char.IsControl)) throw new InvalidDataException();
        foreach (var part in path.Split('/'))
        {
            if (part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') ||
                part.Equals(".git", StringComparison.OrdinalIgnoreCase) ||
                part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                IsDeviceName(part.Split('.')[0].TrimEnd(' ')))
                throw new InvalidDataException();
        }
    }

    internal static FileSystemInfo? Resolve(string root, string path)
    {
        Validate(path);
        var top = new DirectoryInfo(root);
        for (var parent = top; parent is not null; parent = parent.Parent)
            RequireOrdinary(parent);
        FileSystemInfo current = top;
        foreach (var part in path.Split('/'))
        {
            if (current is not DirectoryInfo directory) return null;
            FileSystemInfo? next = null;
            foreach (var child in directory.EnumerateFileSystemInfos())
            {
                if (directory != top && child.Name.Equals(".git", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException();
                if (!child.Name.Equals(part, StringComparison.OrdinalIgnoreCase)) continue;
                if (next is not null || child.Name != part) throw new InvalidDataException();
                RequireOrdinary(child);
                next = child;
            }
            if (next is null) return null;
            current = next;
        }
        return current;
    }

    private static void RequireOrdinary(FileSystemInfo entry)
    {
        if ((entry.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
            throw new InvalidDataException();
    }

    // Recheck the actual handle before reading any bytes. A file can have
    // been redirected or replaced since its parent directory was listed.
    internal static async Task<byte[]> DigestAsync(FileInfo file, CancellationToken token)
    {
        await using var input = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read,
            65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        VerifyHandle(file, input);
        var length = input.Length;
        var digest = await System.Security.Cryptography.SHA256.HashDataAsync(input, token);
        if (input.Position != length || input.Length != length) throw new InvalidDataException();
        return digest;
    }

    internal static void VerifyHandle(FileInfo file, FileStream input)
    {
        var name = new StringBuilder(32768);
        var size = GetFinalPathNameByHandleW(input.SafeFileHandle, name, (uint)name.Capacity, 0);
        if (size == 0 || size >= name.Capacity || name.ToString() != @"\\?\" + file.FullName ||
            !GetFileInformationByHandle(input.SafeFileHandle, out var info) || info.Links != 1)
            throw new InvalidDataException();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        internal uint Attributes;
        internal System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
        internal uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder buffer, uint length, uint flags);

    [DllImport("kernel32.dll")]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation information);
}
