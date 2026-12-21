using System.Security.Cryptography;

// Keep exact names in this capture only. The run report receives the same
// aggregate fingerprint as before, with neither file names nor per-file hashes.
internal sealed class UntrackedCapture
{
    private readonly string _head;
    private readonly byte[] _listing;

    private UntrackedCapture(string head, byte[] listing)
    {
        _head = head;
        _listing = listing;
    }

    internal bool Matches(string? head, byte[] listing) =>
        head == _head && _listing.AsSpan().SequenceEqual(listing);

    // A different baseline can hide an index deletion visible against HEAD.
    // Never reuse the untracked listing if that first comparison was ambiguous.
    internal RegressionChange[]? Compare(string? head, RegressionChange[]? dirty, byte[] raw, byte[] others) =>
        dirty is null ? null : RegressionChange.ParseLocal(raw, others, head, this);

    internal static async Task<UntrackedCapture> ReadAsync(string root, string head, byte[] listing, IncrementalHash hash)
    {
        try
        {
            var snapshot = new UntrackedCapture(head, [.. listing]);
            var paths = WorkObservation.Fields(snapshot._listing).Order(StringComparer.Ordinal);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var files = new List<FileInfo>();
            foreach (var path in paths)
            {
                if (!names.Add(path) || IgnoredScope.Resolve(root, path) is not FileInfo file)
                    throw new InvalidDataException();
                files.Add(file);
            }
            // Validate the complete listing first. Check the final path and
            // link count on each opened handle before reading its bytes.
            foreach (var file in files)
                hash.AppendData(Convert.FromHexString(await IgnoredScope.DigestAsync(file, CancellationToken.None)));
            return snapshot;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or
            ArgumentException or NotSupportedException)
        {
            // An ordinary fallback could itself read this path during repository checks.
            throw new RegressionSelectionException("unverified-untracked-input");
        }
    }
}
