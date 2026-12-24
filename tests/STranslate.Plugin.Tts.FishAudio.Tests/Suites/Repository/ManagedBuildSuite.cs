using System.IO.Compression;
using FishAudioBuild;
using static TestAssertions;

internal static class ManagedBuildSuite
{
    internal static void Options()
    {
        var command = BuildOptions.Parse("test", ["--group", "popup", "--group", "repository", "--results", "报告 1.json"]);
        AssertEqual(true, command is { Clean: true, Test: true, Configuration: "Release" }, "test defaults");
        AssertEqual(true, command.Selection.SequenceEqual(["--group", "popup", "--group", "repository", "--results", "报告 1.json"]), "Preserve each argument");
        AssertEqual(true, BuildOptions.Parse("check", ["--base", "HEAD~2"]).Selection.SequenceEqual(["--affected", "--base", "HEAD~2"]), "check baseline");
        foreach (string[] invalid in new string[][] { ["--configuration", "Release"], ["--group", "popup"], ["--test", "--base", "HEAD"],
            ["--test", "--case"], ["--test", "--all", "--group", "popup"], ["-Release"] })
        {
            try { BuildOptions.Parse("build", invalid); }
            catch (ArgumentException) { continue; }
            throw new InvalidOperationException("Invalid build arguments accepted.");
        }
    }

    internal static async Task FreshPackageAsync()
    {
        using var fixture = new Fixture();
        var release = BuildOptions.Parse("build:release", ["--clean"]);
        var package = fixture.Repo.At(RepositoryLayout.Package);
        File.WriteAllText(package, "last good package");
        foreach (var failure in new[] { "missing", "duplicate", "wrong-output", "wrong-dll", "wrong-manifest", "wrong-name" })
        {
            fixture.Fault = failure;
            fixture.WriteOutput("Release");
            try { await fixture.Pipeline.RunAsync(release); }
            catch (Exception e) when (e is InvalidDataException or IOException)
            {
                AssertEqual("last good package", File.ReadAllText(package), "Rejected output keeps the previous package");
                continue;
            }
            throw new InvalidOperationException($"Accepted {failure} output.");
        }
        foreach (var fault in new[] { "wrong-icon-path", "duplicate-icon-path", "ambiguous-icon-path" })
            await RejectAssetAsync(fault, "Unexpected plugin identity.");
        foreach (var name in new[] { "icon.png", "Assets/Licenses/CLD2.LICENSE.txt", "Assets/Licenses/Octicons.LICENSE.txt",
            "Assets/Licenses/flag-icons.LICENSE.txt", "Languages/ru.xaml", "Languages/tr.json" })
        {
            await RejectAssetAsync("package/" + name, $"Package does not match output: {name}");
            await RejectAssetAsync("source/" + name, $"Package does not match source: {name}");
        }

        async Task RejectAssetAsync(string fault, string expected)
        {
            fixture.Fault = fault;
            try { await fixture.Pipeline.RunAsync(release); }
            catch (InvalidDataException error) when (error.Message == expected)
            {
                AssertEqual("last good package", File.ReadAllText(package), "Invalid package resources cannot replace verified output");
                return;
            }
            throw new InvalidOperationException($"Accepted {fault}.");
        }

        fixture.Fault = "";
        AssertEqual(0, await fixture.Pipeline.RunAsync(release), "Release verifies fresh output before post-clean");
        PackageVerifier.Verify(package, null);
        try { PackageVerifier.Verify(package, fixture.Repo.At(".artifacts/Release")); }
        catch (DirectoryNotFoundException) { return; }
        throw new InvalidOperationException("Missing comparison output must fail.");
    }

    internal static async Task CommandLineAsync()
    {
        using var fixture = new Fixture();
        var package = fixture.WriteOutput("Release");
        var repo = new RepositoryLayout(RegressionSource.FindSourceRoot()!);
        var process = new ProcessRunner(repo, CancellationToken.None);
        string[] command = ["exec", "--runtimeconfig", Path.ChangeExtension(typeof(ManagedBuildSuite).Assembly.Location, ".runtimeconfig.json"),
            typeof(PackageVerifier).Assembly.Location, "verify:package", "--package", package];
        var contents = await process.RunAsync("dotnet", command, capture: true);
        AssertEqual(0, contents.ExitCode, "Standalone CLI accepts a Unicode path containing spaces");
        AssertEqual(true, contents.Output.Contains("No build output compared."), "Contents-only result is explicit");
        var compared = await process.RunAsync("dotnet", [.. command, "--against-output", fixture.Repo.At(".artifacts/Release")], true);
        AssertEqual(0, compared.ExitCode, "CLI checks actual files in the supplied directory");
        File.WriteAllText(fixture.Repo.At(".artifacts/Release/Languages/ru.xaml"), "stale");
        var stale = await process.RunAsync("dotnet", [.. command, "--against-output", fixture.Repo.At(".artifacts/Release")], true);
        AssertEqual(true, stale.ExitCode != 0, "Explicit output comparison must detect mismatched language bytes");
        var missing = await process.RunAsync("dotnet", [.. command, "--against-output", fixture.Repo.At("missing")], true);
        AssertEqual(true, missing.ExitCode != 0, "Explicit comparison never falls back to contents-only verification");
    }

    internal static void PackagePaths()
    {
        using var fixture = new Fixture();
        foreach (var entry in new[] { "/root", "C:/bad", "../escape", @"Assets\alias", "a//b", "PLUGIN.json", "plugin.json",
            "nested/STranslate.Plugin.dll", "iNKORE.UI.WPF.Modern.dll", "WindowsBase.dll" })
        {
            var path = fixture.WriteOutput("Release", extra: entry);
            try { PackageVerifier.Verify(path, null); }
            catch (InvalidDataException) { continue; }
            throw new InvalidOperationException($"Accepted invalid entry {entry}.");
        }
    }

    internal static async Task CleanupAsync()
    {
        using var fixture = new Fixture();
        var repo = fixture.Repo;
        string[] tools = ["FishAudioBuild", "FishAudioRelease", "FishAudioProbe", "FishAudioReadme"];
        var outputs = tools.SelectMany(name => new[] { $"tools/{name}/bin", $"tools/{name}/obj" }).Select(repo.At).ToArray();
        foreach (var output in outputs) Directory.CreateDirectory(output);
        var evidence = repo.At("report.json.generations");
        Directory.CreateDirectory(evidence);
        File.WriteAllText(repo.At(RepositoryLayout.Package), "keep");
        var sentinel = Directory.CreateDirectory(repo.At(".artifacts")).FullName;
        foreach (var option in new[] { "--results", "--rerun-failed" })
        {
            try { await fixture.Pipeline.RunAsync(BuildOptions.Parse("test", [option, "reports/../.artifacts/old.json"])); }
            catch (ArgumentException)
            {
                AssertEqual(true, Directory.Exists(sentinel) && fixture.Calls.Count == 0, "Reject conflicting evidence paths before cleaning");
                continue;
            }
            throw new InvalidOperationException("Accepted a report inside a cleanup directory.");
        }
        ArtifactCleaner.Clean(repo, false);
        AssertEqual(true, outputs.All(Directory.Exists), "Ordinary clean preserves tool intermediates");
        ArtifactCleaner.Clean(repo, true);
        AssertEqual(false, outputs.Any(Directory.Exists), "All managed tool outputs removed");
        AssertEqual(true, Directory.Exists(evidence) && File.Exists(repo.At(RepositoryLayout.Package)), "Keep packages and reports");
        var pipeline = new BuildPipeline(repo, fixture, () => throw new IOException("Controlled cleanup failure"));
        var test = BuildOptions.Parse("test", []);
        fixture.TestExit = 23;
        AssertEqual(23, await pipeline.RunAsync(test), "Primary failure wins");
        fixture.TestExit = 0;
        try { await pipeline.RunAsync(test); }
        catch (IOException ex) when (ex.Message == "Controlled cleanup failure") { return; }
        throw new InvalidOperationException("Cleanup alone must fail.");
    }

    internal sealed class Fixture : IProcessRunner, IDisposable
    {
        private const string Manifest = """{"PluginID":"f1183ad1f848454dad5c4a770a68f36a","ExecuteFileName":"STranslate.Plugin.Tts.FishAudio.dll","IconPath":"icon.png"}""";
        internal RepositoryLayout Repo { get; } = new(Directory.CreateTempSubdirectory("Fish build 测试 ").FullName);
        internal BuildPipeline Pipeline => new(Repo, this);
        internal string Fault { get; set; } = "";
        internal string? Omit { get; set; }
        internal int TestExit { get; set; }
        internal List<string[]> Calls { get; } = [];
        internal Action? FirstBuild { get; set; }

        public Task<CommandResult> RunAsync(string executable, string[] arguments, bool capture = false)
        {
            AssertEqual("dotnet", executable, "Managed build launches dotnet");
            Calls.Add(arguments);
            if (arguments[0] == "run") return Task.FromResult(new CommandResult(TestExit));
            if (arguments[0] == "msbuild")
                return Task.FromResult(new CommandResult(0, Fault == "wrong-output" ? "../foreign" : $"../.artifacts/{arguments[3].Split('=')[1]}/"));
            if (Calls.Count == 1) FirstBuild?.Invoke();
            if (Fault != "missing" && (arguments[3] == "Release" || arguments.Contains("-t:PackageAsSpkg")))
                WriteOutput(arguments[3]);
            return Task.FromResult(new CommandResult(0));
        }

        internal string WriteOutput(string configuration, string? extra = null)
        {
            const string dll = "STranslate.Plugin.Tts.FishAudio.dll";
            var output = Repo.At($".artifacts/{configuration}");
            var plugins = Directory.CreateDirectory(Path.Combine(output, "plugins")).FullName;
            Directory.CreateDirectory(Repo.At(RepositoryLayout.Plugin));
            var manifest = Fault switch
            {
                "wrong-icon-path" => Manifest.Replace("icon.png", "wrong.png"),
                "duplicate-icon-path" => Manifest.Replace("{", "{\"IconPath\":\"wrong.png\","),
                "ambiguous-icon-path" => Manifest.Replace("}", ",\"iconpath\":\"wrong.png\"}"),
                _ => Manifest
            };
            File.WriteAllText(Repo.At($"{RepositoryLayout.Plugin}/plugin.json"), manifest);
            File.WriteAllText(Path.Combine(output, "plugin.json"), Fault == "wrong-manifest" ? "{}" : manifest);
            File.WriteAllText(Path.Combine(output, dll), Fault == "wrong-dll" ? "other" : "payload");
            var path = Path.Combine(plugins, Fault == "wrong-name" ? "other.spkg" : RepositoryLayout.Package);
            if (Fault == "duplicate") File.WriteAllText(Path.Combine(plugins, "extra.spkg"), "other");
            File.Delete(path);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            var names = new List<string> { dll, "plugin.json", "NAudio.Core.dll", "NAudio.WinMM.dll",
                "MessagePack.dll", "MessagePack.Annotations.dll", "Microsoft.NET.StringTools.dll",
                RepositoryLayout.Plugin + ".deps.json",
                "Panlingo.LanguageIdentification.CLD2.dll", "Panlingo.LanguageIdentification.CLD2.Native.dll",
                "runtimes/win-x64/native/libcld2.dll" };
            var assets = new List<string> { "icon.png", "Assets/Licenses/CLD2.LICENSE.txt", "Assets/Licenses/Octicons.LICENSE.txt", "Assets/Licenses/flag-icons.LICENSE.txt" };
            foreach (var language in new[] { "en", "zh-cn", "zh-tw", "ja", "ko", "ru", "tr" })
                assets.AddRange([$"Languages/{language}.json", $"Languages/{language}.xaml"]);
            foreach (var name in assets)
            {
                var source = Repo.At($"{RepositoryLayout.Plugin}/{name}");
                var built = Path.Combine(output, name);
                Directory.CreateDirectory(Path.GetDirectoryName(source)!);
                Directory.CreateDirectory(Path.GetDirectoryName(built)!);
                File.WriteAllText(source, Fault == "source/" + name ? "changed" : "payload");
                File.WriteAllText(built, "payload");
            }
            names.AddRange(assets);
            if (extra is not null) names.Add(extra);
            foreach (var name in names.Where(name => name != Omit))
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(name == "plugin.json" ? manifest :
                    Fault == "package/" + name ? "stale" : "payload");
            }
            return path;
        }

        public void Dispose() => Directory.Delete(Repo.Root, recursive: true);
    }
}
