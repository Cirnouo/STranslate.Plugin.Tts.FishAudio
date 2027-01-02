using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace FishAudioBuild;

internal static class PackageArtifact
{
    internal static void Write(Func<string, string?> read)
    {
        var output = read("GITHUB_OUTPUT");
        var sha = read("GITHUB_SHA") ?? "";
        if (read("GITHUB_EVENT_NAME") != "push" || read("GITHUB_REF_TYPE") != "branch" || read("GITHUB_REF") != "refs/heads/main" ||
            string.IsNullOrWhiteSpace(output) || !Path.IsPathFullyQualified(output) ||
            !Regex.IsMatch(sha, @"\A[a-f0-9]{40}\z") ||
            !long.TryParse(read("GITHUB_RUN_ID"), NumberStyles.None, CultureInfo.InvariantCulture, out var run) || run <= 0 ||
            !int.TryParse(read("GITHUB_RUN_ATTEMPT"), NumberStyles.None, CultureInfo.InvariantCulture, out var attempt) || attempt <= 0)
            throw new InvalidDataException("Invalid validation artifact context.");

        File.AppendAllText(output, $"name=verified-package-{sha}-{run}-{attempt}\n", new UTF8Encoding(false));
    }
}
