using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

// A scope is one literal repository-relative name. Inspect directory metadata
// before asking Git to enumerate ignored files. Never follow an alias.
internal sealed record IgnoredScope(string Path, string Kind)
{
    private static readonly string[] Devices = ["CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$"];

    internal static void Validate(string path)
    {
        WorkFileLookup.Validate(path);
        foreach (var part in path.Split('/'))
        {
            var stem = part.Split('.')[0].TrimEnd(' ');
            if (part.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 ||
                Devices.Contains(stem, StringComparer.OrdinalIgnoreCase) ||
                stem.Length == 4 && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
                    stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) && "0123456789¹²³".Contains(stem[3]))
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

    internal Dictionary<string, FileInfo> Inventory(FileSystemInfo entry, CancellationToken token)
    {
        var files = new Dictionary<string, FileInfo>(StringComparer.Ordinal);
        var queue = new Stack<(string Name, FileSystemInfo Item)>();
        queue.Push((Path, entry));
        while (queue.TryPop(out var current))
        {
            token.ThrowIfCancellationRequested();
            RequireOrdinary(current.Item);
            if (current.Item is FileInfo file)
            {
                files.Add(current.Name, file);
                continue;
            }
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var child in ((DirectoryInfo)current.Item).EnumerateFileSystemInfos())
            {
                Validate(child.Name);
                if (!names.Add(child.Name)) throw new InvalidDataException();
                queue.Push((current.Name + "/" + child.Name, child));
            }
        }
        return files;
    }

    internal string[] Select(byte[] listing, IReadOnlyDictionary<string, FileInfo> files)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in WorkObservation.Fields(listing))
        {
            Validate(name);
            var authorized = Kind == "file" ? name == Path : name.StartsWith(Path + "/", StringComparison.Ordinal);
            if (!authorized || !files.ContainsKey(name) || !names.Add(name)) throw new InvalidDataException();
        }
        return names.Order(StringComparer.Ordinal).ToArray();
    }

    // Recheck the actual handle before reading any bytes. A file can have
    // been redirected or replaced since its parent directory was listed.
    internal static async Task<string> DigestAsync(FileInfo file, CancellationToken token)
    {
        await using var input = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read,
            65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var name = new StringBuilder(32768);
        var size = GetFinalPathNameByHandleW(input.SafeFileHandle, name, (uint)name.Capacity, 0);
        if (size == 0 || size >= name.Capacity || name.ToString() != @"\\?\" + file.FullName ||
            !GetFileInformationByHandle(input.SafeFileHandle, out var info) || info.Links != 1)
            throw new InvalidDataException();
        return (await WorkFileIdentity.ReadAsync(input, null, false, token)).Sha256;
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
