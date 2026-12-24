using FishAudioBuild;
using static TestAssertions;

internal static class BuildCommandSuite
{
    private static readonly string[] Outputs =
    [
        "bin", "obj", ".artifacts", "STranslate.Plugin.Tts.FishAudio/bin", "STranslate.Plugin.Tts.FishAudio/obj",
        "STranslate.Plugin.Tts.FishAudio/.artifacts", "tests/STranslate.Plugin.Tts.FishAudio.Tests/obj",
        "tests/STranslate.Plugin.Tts.FishAudio.Tests/bin"
    ];

    internal static void ConfigurationParameterIsRejected() => Reject("--configuration", "Release");
    internal static void TestSelectionWithoutTestIsRejected() => Reject("--group", "settings.storage");

    private static void Reject(params string[] arguments)
    {
        try { BuildOptions.Parse("build", arguments); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("Invalid options must be rejected before starting a build.");
    }

    internal static void TestSelectionArgumentsReachRunner()
    {
        using var fixture = new ManagedBuildSuite.Fixture();
        string[] selection = ["--group", "settings.storage", "--case", "settings.storage/round-trip", "--partition", "core",
            "--results", "selected results.json", "--affected", "--base", "origin/main"];
        AssertEqual(0, Run(fixture, ["--release", "--test", .. selection]), "Selected regression succeeds");
        var args = fixture.Calls.Single(call => call[0] == "run");
        AssertEqual(true, args.SequenceEqual(["run", "--project", RepositoryLayout.Projects[1], "-c", "Release", "--", .. selection]),
            "Runner gets each original argument after the separator");
    }

    internal static void FailedSelectedTestsKeepExitCode() => Failure(["--release", "--group", "settings.storage"]);
    internal static void CleanBuildCleansAfterFailedRegressionTests() => Failure([]);

    private static void Failure(string[] extra)
    {
        using var fixture = new ManagedBuildSuite.Fixture { TestExit = 23 };
        Seed(fixture);
        AssertEqual(23, Run(fixture, ["--test", "--clean", .. extra]), "Preserve regression failure");
        AssertClean(fixture);
    }

    internal static void ReleaseSwitchSelectsReleaseWithoutDebugPackaging()
    {
        using var fixture = new ManagedBuildSuite.Fixture();
        fixture.WriteOutput("Debug", extra: "debug-only.txt");
        AssertEqual(0, Run(fixture, "--release", "--clean"), "Release build");
        AssertEqual("Release", fixture.Calls[0][3], "Release selected");
        AssertEqual(false, fixture.Calls.Any(args => args.Contains("-t:PackageAsSpkg")), "No explicit Release packaging");
        using var zip = System.IO.Compression.ZipFile.OpenRead(fixture.Repo.At(RepositoryLayout.Package));
        AssertEqual(true, zip.GetEntry("debug-only.txt") is null, "Debug content remains isolated");
    }

    internal static void PackageMissingAudioRuntimeDependencyFails()
    {
        Missing("NAudio.Core.dll");
        Missing("NAudio.WinMM.dll");
    }

    internal static void PackageMissingStreamingRuntimeDependencyFails()
    {
        Missing("MessagePack.dll");
        Missing("MessagePack.Annotations.dll");
        Missing("Microsoft.NET.StringTools.dll");
        Missing("Panlingo.LanguageIdentification.CLD2.dll");
        Missing("Panlingo.LanguageIdentification.CLD2.Native.dll");
        Missing("runtimes/win-x64/native/libcld2.dll");
        Missing("Assets/Licenses/CLD2.LICENSE.txt");
        Missing(RepositoryLayout.Plugin + ".deps.json");
    }

    internal static void PackageMissingIconFails() => Missing("icon.png");
    internal static void PackageMissingRussianXamlFails() => Missing("Languages/ru.xaml");
    internal static void PackageMissingTurkishMetadataFails() => Missing("Languages/tr.json");
    internal static void PackageMissingOcticonsNoticeFails() => Missing("Assets/Licenses/Octicons.LICENSE.txt");
    internal static void PackageMissingFlagIconsNoticeFails() => Missing("Assets/Licenses/flag-icons.LICENSE.txt");

    private static void Missing(string name)
    {
        using var fixture = new ManagedBuildSuite.Fixture { Omit = name };
        try { Run(fixture); }
        catch (InvalidDataException ex) when (ex.Message.Contains(name, StringComparison.Ordinal)) { return; }
        throw new InvalidOperationException("Missing required file was not identified.");
    }

    internal static void OrdinaryBuildCleansEveryArtifactDirectoryBeforeBuilding()
    {
        using var fixture = new ManagedBuildSuite.Fixture();
        Seed(fixture);
        fixture.FirstBuild = () =>
        {
            foreach (var path in Outputs.Select(fixture.Repo.At))
            {
                AssertEqual(false, Directory.Exists(path), "Each previous directory is gone before build");
                Directory.CreateDirectory(path);
            }
        };
        AssertEqual(0, Run(fixture), "Ordinary Debug build");
        AssertEqual("Debug", fixture.Calls[0][3], "Default Debug");
        AssertEqual(true, fixture.Calls.Any(args => args.Contains("-t:PackageAsSpkg")), "Explicit Debug packaging");
        AssertEqual(true, Outputs.All(path => Directory.Exists(fixture.Repo.At(path))), "Preserve new intermediates");
        AssertEqual(true, File.Exists(fixture.Repo.At(RepositoryLayout.Package)), "Preserve inspected package");
    }

    internal static void CleanBuildCleansEveryArtifactDirectoryAfterBuilding()
    {
        using var fixture = new ManagedBuildSuite.Fixture();
        Seed(fixture);
        fixture.FirstBuild = () => AssertEqual(true, Outputs.All(path => Directory.Exists(fixture.Repo.At(path))), "Defer cleanup");
        AssertEqual(0, Run(fixture, "--clean"), "Post-clean build");
        AssertClean(fixture);
    }

    private static void Seed(ManagedBuildSuite.Fixture fixture)
    {
        foreach (var path in Outputs) Directory.CreateDirectory(fixture.Repo.At(path));
    }

    private static void AssertClean(ManagedBuildSuite.Fixture fixture)
    {
        AssertEqual(false, Outputs.Any(path => Directory.Exists(fixture.Repo.At(path))), "Every intermediate is removed");
        AssertEqual(true, File.Exists(fixture.Repo.At(RepositoryLayout.Package)), "Keep verified package");
    }

    // The injected process boundary completes synchronously, including for legacy sync selectors.
    private static int Run(ManagedBuildSuite.Fixture fixture, params string[] args) =>
        fixture.Pipeline.RunAsync(BuildOptions.Parse("build", args)).GetAwaiter().GetResult();
}
