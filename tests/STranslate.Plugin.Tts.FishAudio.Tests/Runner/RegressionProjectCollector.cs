using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FishAudioBuild;

// This is an explicit trusted operation in a separately prepared checkout.
// The caller reviews the project and its imports before launching the collector.
internal static class RegressionProjectCollector
{
    internal static async Task<int> RunAsync(string expectedCommit, TextWriter output)
    {
        var repo = RepositoryLayout.Current();
        var tree = await RegressionTree.ReadAsync(repo.Root, expectedCommit);
        var sdk = RegressionReport.BuildMetadata("RegressionBuildSdk");
        if (RegressionReport.BuildMetadata("RegressionBuildConfiguration") != "Release" || !Version.TryParse(sdk, out _))
            throw new InvalidDataException();
        await RequireCleanAsync(repo, tree);
        var restores = RepositoryLayout.Projects.ToDictionary(project => project, project => CheckRestore(repo, project));
        var owners = new List<ProjectInputOwner>();
        string? build = null;
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        foreach (var project in RepositoryLayout.Projects)
        {
            var assets = restores[project];
            var bytes = await EvaluateAsync(repo, project, limit.Token);
            using var json = JsonDocument.Parse(bytes);
            var properties = json.RootElement.GetProperty("Properties");
            string Property(string key) => properties.GetProperty(key).GetString() ?? throw new InvalidDataException();
            build ??= Property("MSBuildVersion");
            var framework = Property("TargetFramework");
            if (Property("Configuration") != "Release" || Property("Platform") != "AnyCPU" ||
                Property("NETCoreSdkVersion") != sdk || Property("MSBuildVersion") != build ||
                Property("TargetFrameworks").Length != 0 ||
                !SamePath(Property("MSBuildProjectFullPath"), repo.OwnedPath(project)) ||
                !SamePath(Property("ProjectAssetsFile"), assets.Path))
                throw new InvalidDataException();

            using var restore = JsonDocument.Parse(File.ReadAllBytes(assets.Path));
            RequireRestoredReferences(restore.RootElement.GetProperty("project"), framework, json.RootElement.GetProperty("Items"));
            var items = ReadItems(repo, tree, json.RootElement.GetProperty("Items"));
            // MSBuildAllProjects can be incomplete. Bind the reported import list
            // and the restored inputs without exporting their machine-local paths.
            var imports = ProjectInputManifest.Digest(Encoding.UTF8.GetBytes(Property("MSBuildAllProjects")));
            owners.Add(new(project, framework, assets.Digest, imports, items));
        }
        await RequireCleanAsync(repo, tree);
        if (owners.Any(owner => CheckRestore(repo, owner.Project).Digest != owner.Assets)) throw new InvalidDataException();
        var manifest = new ProjectInputManifest(ProjectInputManifest.Version, tree.Commit, tree.Tree, "Release",
            sdk, build ?? throw new InvalidDataException(), "AnyCPU", owners.ToArray());
        if (!manifest.Matches(tree, sdk)) throw new InvalidDataException();
        var payload = JsonSerializer.SerializeToUtf8Bytes(manifest);
        ProjectInputManifest.Decode(payload);
        var digest = ProjectInputManifest.Digest(payload);
        var location = new RepositoryLayout(RegressionSource.FindSourceRoot() ?? throw new InvalidDataException());
        Directory.CreateDirectory(location.OwnedPath(".scratch/input-evidence"));
        var file = location.OwnedPath($".scratch/input-evidence/{digest}.json");
        if (!File.Exists(file))
        {
            var temporary = location.OwnedPath($".scratch/input-evidence/{Guid.NewGuid():N}.tmp");
            var owned = false;
            try
            {
                await using (var writer = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    owned = true;
                    await writer.WriteAsync(payload, limit.Token);
                }
                File.Move(temporary, file);
            }
            catch
            {
                try { if (owned) File.Delete(temporary); } catch { }
                throw;
            }
        }
        if (ProjectInputEvidence.Load(location, digest, tree).Manifest is null) throw new InvalidDataException();
        await output.WriteLineAsync(digest);
        return 0;
    }

    private static bool SamePath(string actual, string expected) =>
        Path.IsPathFullyQualified(actual) && string.Equals(Path.GetFullPath(actual), Path.GetFullPath(expected), StringComparison.OrdinalIgnoreCase);

    internal static ProjectInputItem[] ReadItems(RepositoryLayout repo, RegressionTree tree, JsonElement items)
    {
        var result = new List<ProjectInputItem>();
        foreach (var kind in ProjectInputManifest.Kinds)
        {
            foreach (var value in items.GetProperty(kind).EnumerateArray())
            {
                string Field(string key) => value.TryGetProperty(key, out var field)
                    ? (field.GetString() ?? throw new InvalidDataException()).Replace('\\', '/') : "";
                var absolute = Field("FullPath");
                if (!Path.IsPathFullyQualified(absolute)) throw new InvalidDataException();
                var path = Path.GetRelativePath(repo.Root, absolute).Replace('\\', '/');
                if (!tree.ContainsFile(path)) throw new InvalidDataException();
                result.Add(new(path, kind, Field("Link"), Field("LogicalName"), Field("TargetPath"),
                    Field("CopyToOutputDirectory"), Field("CopyToPublishDirectory")));
            }
        }
        return result.OrderBy(item => item.Path, StringComparer.Ordinal)
            .ThenBy(item => item.Kind, StringComparer.Ordinal).ThenBy(item => item.Link, StringComparer.Ordinal)
            .ThenBy(item => item.LogicalName, StringComparer.Ordinal).ThenBy(item => item.TargetPath, StringComparer.Ordinal)
            .ThenBy(item => item.CopyToOutputDirectory, StringComparer.Ordinal)
            .ThenBy(item => item.CopyToPublishDirectory, StringComparer.Ordinal).ToArray();
    }

    // The maintained projects currently use explicit package versions and
    // one framework each. An older restore in the same directory can also
    // report success, so compare its requests with this evaluation.
    internal static void RequireRestoredReferences(JsonElement restored, string framework, JsonElement evaluated)
    {
        var target = restored.GetProperty("frameworks").EnumerateObject().Single().Value;
        var restore = restored.GetProperty("restore").GetProperty("frameworks").EnumerateObject().Single().Value;
        if (target.GetProperty("targetAlias").GetString() != framework ||
            restore.GetProperty("targetAlias").GetString() != framework) throw new InvalidDataException();

        var packages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (target.TryGetProperty("dependencies", out var dependencies))
            foreach (var dependency in dependencies.EnumerateObject())
                packages.Add(dependency.Name, dependency.Value.GetProperty("version").GetString() ?? throw new InvalidDataException());
        foreach (var package in evaluated.GetProperty("PackageReference").EnumerateArray())
        {
            var id = package.GetProperty("Identity").GetString() ?? throw new InvalidDataException();
            var version = package.GetProperty("Version").GetString();
            if (!Version.TryParse(version, out _) || !packages.Remove(id, out var range) || range != $"[{version}, )")
                throw new InvalidDataException();
        }
        if (packages.Count != 0) throw new InvalidDataException();

        var references = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var reference in restore.GetProperty("projectReferences").EnumerateObject())
            references.Add(Path.GetFullPath(reference.Value.GetProperty("projectPath").GetString()!));
        foreach (var reference in evaluated.GetProperty("ProjectReference").EnumerateArray())
            if (!references.Remove(Path.GetFullPath(reference.GetProperty("FullPath").GetString()!)))
                throw new InvalidDataException();
        if (references.Count != 0) throw new InvalidDataException();
    }

    private static (string Path, string Digest) CheckRestore(RepositoryLayout repo, string project)
    {
        var folder = Path.GetDirectoryName(project) + "/obj/";
        var prefix = Path.GetFileName(project) + ".nuget.g.";
        var assets = repo.OwnedPath(folder + "project.assets.json");
        using var input = File.OpenRead(assets);
        using var document = JsonDocument.Parse(input);
        var restore = document.RootElement.GetProperty("project").GetProperty("restore");
        if (!SamePath(restore.GetProperty("projectPath").GetString()!, repo.OwnedPath(project))) throw new InvalidDataException();
        using var cache = JsonDocument.Parse(File.ReadAllBytes(repo.OwnedPath(folder + "project.nuget.cache")));
        if (!cache.RootElement.GetProperty("success").GetBoolean() ||
            !SamePath(cache.RootElement.GetProperty("projectFilePath").GetString()!, repo.OwnedPath(project))) throw new InvalidDataException();
        var imports = new[] { prefix + "props", prefix + "targets" };
        foreach (var file in Directory.EnumerateFiles(repo.OwnedPath(folder.TrimEnd('/'))))
            if (Path.GetExtension(file).ToLowerInvariant() is ".props" or ".targets" &&
                !imports.Contains(Path.GetFileName(file), StringComparer.Ordinal)) throw new InvalidDataException();
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var name in new[] { "project.assets.json", "project.nuget.cache", imports[0], imports[1] })
        {
            using var stream = File.OpenRead(repo.OwnedPath(folder + name));
            digest.AppendData(SHA256.HashData(stream));
        }
        return (assets, Convert.ToHexStringLower(digest.GetHashAndReset()));
    }

    private static async Task RequireCleanAsync(RepositoryLayout repo, RegressionTree tree)
    {
        async Task<string> Read(params string[] args)
        {
            var bytes = await RegressionSource.ReadGitObjectsAsync(repo.Root, args) ?? throw new InvalidDataException();
            return new UTF8Encoding(false, true).GetString(bytes).TrimEnd('\r', '\n');
        }

        if (!SamePath(await Read("rev-parse", "--show-toplevel"), repo.Root) ||
            await Read("rev-parse", "HEAD") != tree.Commit || await Read("rev-parse", "HEAD^{tree}") != tree.Tree ||
            await Read("status", "--porcelain=v1", "--untracked-files=all", "--ignore-submodules=none", "-z") != "")
            throw new InvalidDataException();
        var tracked = (await Read("ls-files", "-v", "-z")).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        if (tracked.Length != tree.Count || tracked.Any(line => !line.StartsWith("H ", StringComparison.Ordinal) ||
            !tree.ContainsFile(line[2..]) || !File.Exists(repo.OwnedPath(line[2..])))) throw new InvalidDataException();
        foreach (var parent in Ancestors(repo.Root))
        {
            if (parent.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                new[] { "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", "Directory.Build.rsp" }
                    .Any(name => File.Exists(Path.Combine(parent.FullName, name)))) throw new InvalidDataException();
        }
        var ignored = await Read("ls-files", "--others", "--ignored", "--exclude-standard", "-z");
        var prefixes = RepositoryLayout.Projects.SelectMany(project =>
        {
            var folder = Path.GetDirectoryName(project)!.Replace('\\', '/') + "/";
            return new[] { folder + "obj/", folder + "bin/" };
        }).ToArray();
        foreach (var path in ignored.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!prefixes.Any(prefix => path.StartsWith(prefix, StringComparison.Ordinal)) ||
                !File.Exists(repo.OwnedPath(path))) throw new InvalidDataException();
        }

        static IEnumerable<DirectoryInfo> Ancestors(string root)
        {
            for (var parent = Directory.GetParent(root); parent is not null; parent = parent.Parent) yield return parent;
        }
    }

    private static async Task<byte[]> EvaluateAsync(RepositoryLayout repo, string project, CancellationToken cancellation)
    {
        var host = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", "dotnet.exe"));
        var start = new ProcessStartInfo(host)
        {
            WorkingDirectory = repo.Root, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.Environment.Clear();
        foreach (var key in new[] { "SystemRoot", "TEMP", "TMP", "USERPROFILE", "LOCALAPPDATA", "APPDATA", "NUGET_PACKAGES", "ProgramFiles", "ProgramFiles(x86)" })
            if (Environment.GetEnvironmentVariable(key) is { } value) start.Environment[key] = value;
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_NOLOGO"] = "1";
        start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en-US";
        foreach (var arg in new[]
        {
            "msbuild", project, "-nologo", "-noAutoResponse", "-nodeReuse:false", "-p:Configuration=Release", "-p:Platform=AnyCPU",
            "-getProperty:Configuration,Platform,NETCoreSdkVersion,MSBuildVersion,MSBuildProjectFullPath,ProjectAssetsFile,TargetFramework,TargetFrameworks,MSBuildAllProjects",
            "-getItem:PackageReference," + string.Join(',', ProjectInputManifest.Kinds)
        }) start.ArgumentList.Add(arg);
        cancellation.ThrowIfCancellationRequested();
        using var process = Process.Start(start) ?? throw new InvalidOperationException();
        using var output = new MemoryStream();
        var stdout = process.StandardOutput.BaseStream.CopyToAsync(output, cancellation);
        var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null, cancellation);
        try
        {
            await process.WaitForExitAsync(cancellation);
            await Task.WhenAll(stdout, stderr).WaitAsync(cancellation);
            if (process.ExitCode != 0 || output.Length > ProjectInputManifest.MaxBytes) throw new InvalidDataException();
            return output.ToArray();
        }
        catch
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            throw;
        }
    }
}
