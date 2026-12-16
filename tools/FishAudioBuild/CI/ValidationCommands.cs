using System.IO.Compression;
using System.Text.RegularExpressions;

namespace FishAudioBuild;

internal static class ValidationCommands
{
    internal static async Task<int> ProjectsAsync(IProcessRunner processes, bool audit)
    {
        foreach (var project in RepositoryLayout.Projects)
        {
            string[] args = audit
                ? ["restore", project, "--force", "-p:NuGetAudit=true", "-p:NuGetAuditMode=all", "-p:NuGetAuditLevel=low",
                    "-p:WarningsAsErrors=NU1900%3BNU1901%3BNU1902%3BNU1903%3BNU1904%3BNU1905"]
                : ["build", project, "-c", "Release", "--no-incremental", "-p:EnableAutoPackage=false"];
            var result = await processes.RunAsync("dotnet", args);
            if (result.ExitCode != 0) return result.ExitCode;
        }
        return 0;
    }

    internal static void VerifyExtraction(string? database)
    {
        if (string.IsNullOrWhiteSpace(database)) throw new InvalidDataException("Missing CodeQL database location.");
        using var archive = ZipFile.OpenRead(Path.Combine(database, "csharp", "src.zip"));
        foreach (var project in RepositoryLayout.Projects)
        {
            var file = Path.GetFileNameWithoutExtension(project) switch
            {
                RepositoryLayout.Plugin => "Main.cs",
                "FishAudioRelease" => "Publisher.cs",
                _ => "Program.cs"
            };
            var suffix = "/" + project[..(project.LastIndexOf('/') + 1)] + file;
            if (archive.Entries.Count(entry => entry.FullName.Replace('\\', '/').EndsWith(suffix, StringComparison.Ordinal)) != 1)
                throw new InvalidDataException($"Missing or ambiguous CodeQL extraction for {project}.");
        }
    }

    internal static async Task<int> CommitsAsync(IProcessRunner processes, Func<string, string?> read)
    {
        var sha = read("COMMIT_SHA");
        if (!IsSha(sha)) throw new InvalidDataException("Invalid commit SHA.");
        var pullRequest = read("EVENT_NAME") == "pull_request";
        string range;
        if (pullRequest)
        {
            var from = read("PR_BASE");
            var to = read("PR_HEAD");
            if (!IsSha(from) || !IsSha(to)) throw new InvalidDataException("Invalid PR commit range.");
            range = $"{from}..{to}";
        }
        else
        {
            var before = read("PUSH_BEFORE");
            range = IsSha(before) && before != new string('0', 40) ? $"{before}..{sha}" : $"{sha}^!";
        }

        var result = await processes.RunAsync("git", ["log", "-z", "--format=%s", range, "--"], capture: true);
        if (result.ExitCode != 0) return result.ExitCode;
        var subjects = result.Output.Split('\0').ToList();
        if (subjects[^1] == "") subjects.RemoveAt(subjects.Count - 1);
        if (subjects.Count == 0) throw new InvalidDataException("Empty commit range.");
        if (pullRequest) subjects.Add(read("PR_TITLE") ?? "");
        foreach (var subject in subjects)
            if (!Regex.IsMatch(subject, @"\A(feat|fix|docs|style|refactor|perf|test|build|ci|chore|revert)(\([^()\r\n]+\))?!?: \S[^\r\n]*\z",
                RegexOptions.NonBacktracking))
                throw new InvalidDataException("A title or commit subject does not follow Conventional Commits.");
        return 0;

        static bool IsSha(string? value) => value is not null && Regex.IsMatch(value, @"\A[a-f0-9]{40}\z");
    }
}
