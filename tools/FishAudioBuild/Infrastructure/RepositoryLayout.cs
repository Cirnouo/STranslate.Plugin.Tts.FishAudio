namespace FishAudioBuild;

internal sealed class RepositoryLayout(string root)
{
    internal const string Plugin = "STranslate.Plugin.Tts.FishAudio";
    internal const string Runner = Plugin + ".Tests";
    internal const string Package = Plugin + ".spkg";
    internal static readonly string[] Tools = ["FishAudioBuild", "FishAudioProbe", "FishAudioReadme", "FishAudioRelease"];
    internal static readonly string[] Projects =
    [
        $"{Plugin}/{Plugin}.csproj", $"tests/{Runner}/{Runner}.csproj",
        .. Tools.Select(tool => $"tools/{tool}/{tool}.csproj")
    ];

    internal string Root { get; } = Path.GetFullPath(root);
    internal string At(string relative) => Path.GetFullPath(relative, Root);

    internal static RepositoryLayout Current()
    {
        var repo = new RepositoryLayout(Environment.CurrentDirectory);
        if (!File.Exists(repo.At("global.json")) || Projects.Any(path => !File.Exists(repo.At(path))))
            throw new InvalidOperationException("Run from the root of the Fish Audio checkout.");
        return repo;
    }

    // Only literal project-owned paths reach this method. Reject redirected ancestors
    // before any operation that deletes, replaces or recursively traverses a directory.
    internal string OwnedPath(string relative)
    {
        var path = Root;
        foreach (var part in relative.Split('/', '\\'))
        {
            if (part is "" or "." or ".." || part.Contains(':'))
                throw new InvalidOperationException("Invalid artifact location.");
            path = Path.Combine(path, part);
            if (new FileInfo(path).LinkTarget is not null ||
                (Directory.Exists(path) || File.Exists(path)) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidOperationException("Refusing to modify a linked artifact path.");
        }
        return path;
    }
}
