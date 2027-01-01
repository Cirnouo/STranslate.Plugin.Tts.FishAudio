using System.Text.RegularExpressions;

namespace FishAudioRelease;

internal static class WorkflowTests
{
    internal static void Run(string root)
    {
        var validation = File.ReadAllText(Path.Combine(root, ".github", "workflows", "validation.yml")).Replace("\r\n", "\n");
        var release = File.ReadAllText(Path.Combine(root, ".github", "workflows", "dotnet.yml")).Replace("\r\n", "\n");
        SelfTest.Equal(true, validation.Contains("value: ${{ jobs.build-test-package.outputs.package-artifact }}", StringComparison.Ordinal));
        SelfTest.Equal(true, validation.Contains("package-artifact: ${{ steps.package-artifact.outputs.name }}", StringComparison.Ordinal));
        SelfTest.Equal(true, validation.Contains("run: mise run ci:package-artifact", StringComparison.Ordinal));
        SelfTest.Equal(true, validation.Contains("name: ${{ steps.package-artifact.outputs.name }}", StringComparison.Ordinal));
        SelfTest.Equal(true, release.Contains("name: ${{ needs.verify.outputs.package-artifact }}", StringComparison.Ordinal));
        SelfTest.Equal(false, release.Contains("github.run_attempt", StringComparison.Ordinal));
        SelfTest.Equal(true, validation.Contains("PR_TITLE: ${{ github.event.pull_request.title }}", StringComparison.Ordinal));
        SelfTest.Equal(true, validation.Contains("run: mise run ci:commits", StringComparison.Ordinal));
        SelfTest.Equal(true, validation.Contains("PR_BASE: ${{ github.event.pull_request.base.sha }}", StringComparison.Ordinal));
        SelfTest.Equal(true, validation.Contains("PR_HEAD: ${{ github.event.pull_request.head.sha }}", StringComparison.Ordinal));

        var gate = validation[Position(validation, "\n  build-test-package:")..];
        var canonical = Position(gate, "      - name: Canonicalize package container and verify unchanged payload identity");
        var verify = Position(gate, "      - name: Validate release event, annotated tag and packaged manifest offline");
        var upload = Position(gate, "      - name: Preserve exact verified release package");
        SelfTest.Equal(true, canonical < verify && verify < upload);
        var verifyStep = gate[verify..upload];
        const string annotations = "FISH_AUDIO_RELEASE_TAG_OBJECTS: ${{ vars.FISH_AUDIO_RELEASE_TAG_OBJECTS }}";
        SelfTest.Equal(true, verifyStep.Contains(annotations, StringComparison.Ordinal));
        var setupStart = Position(release, "uses: jdx/mise-action@");
        var setup = release[setupStart..release.IndexOf("\n      - ", setupStart, StringComparison.Ordinal)];
        SelfTest.Equal(true, Regex.IsMatch(setup, @"(?m)^ +github_token: '' *$"));
        var publishStep = release[Position(release, "      - name: Validate draft, upload and verify package, then publish")..];
        SelfTest.Equal(true, publishStep.Contains(annotations, StringComparison.Ordinal));
        SelfTest.Equal(true, gate[canonical..verify].Contains("run: mise run ci:canonicalize-package", StringComparison.Ordinal));
        SelfTest.Equal(true, Position(release, "run: mise run ci:prepare-release") < Position(release, "run: mise run ci:publish"));
        SelfTest.Equal(true, publishStep.Contains("run: mise run ci:publish", StringComparison.Ordinal));
        SelfTest.Equal(true, publishStep.Contains("GITHUB_TOKEN: ${{ github.token }}", StringComparison.Ordinal));
        SelfTest.Equal(true, release[Position(release, "\n  publish:")..].Contains("contents: write", StringComparison.Ordinal));
        SelfTest.Equal(false, validation.Contains("run: mise run ci:publish", StringComparison.Ordinal));
        SelfTest.Equal(true, Regex.IsMatch(verifyStep, @"(?m)^\s+run: mise run ci:verify-release\s*$"));
        SelfTest.Equal(true, gate[upload..].Contains("uses: actions/upload-artifact@", StringComparison.Ordinal));
        SelfTest.Equal(true, Position(gate, "Require every validation prerequisite to succeed") < Position(gate, "Checkout exact validation commit"));
        SelfTest.Equal(true, Position(gate, "run: mise run ci:verify-reports") < Position(gate, "run: mise run build:release"));
        foreach (var job in new[] { "route", "supply-chain-security", "commit-messages", "regression" })
            SelfTest.Equal(true, gate.Contains($"needs.{job}.result != 'success'", StringComparison.Ordinal));
        SelfTest.Equal(true, gate.Contains("needs: [supply-chain-security, commit-messages, regression, route]", StringComparison.Ordinal));
        SelfTest.Equal(true, gate.Contains("actions: read", StringComparison.Ordinal));
        SelfTest.Equal(true, gate.Contains("github-token: ${{ github.token }}", StringComparison.Ordinal) &&
            gate.Contains("run-id: ${{ github.run_id }}", StringComparison.Ordinal) && gate.Contains("merge-multiple: false", StringComparison.Ordinal));
        var caller = release[Position(release, "\n  verify:")..Position(release, "\n  publish:")];
        SelfTest.Equal(true, caller.Contains("contents: read", StringComparison.Ordinal) && caller.Contains("actions: read", StringComparison.Ordinal));
        SelfTest.Equal(false, validation.Contains("contents: write", StringComparison.Ordinal));
        var prepare = File.ReadAllText(Path.Combine(root, ".github", "workflows", "prepare-release.yml")).Replace("\r\n", "\n");
        SelfTest.Equal(true, Regex.IsMatch(prepare, @"(?m)^on:\n  workflow_dispatch:\n"));
        SelfTest.Equal(true, prepare.Contains("if: github.ref == 'refs/heads/main'", StringComparison.Ordinal));
        SelfTest.Equal(true, prepare.Contains("persist-credentials: false", StringComparison.Ordinal));
        SelfTest.Equal(true, Position(prepare, "run: mise run ci:prepare-release\n") < Position(prepare, "run: mise run ci:prepare-release-pr\n"));
        SelfTest.Equal(false, prepare.Contains("ci:publish", StringComparison.Ordinal));
        Console.WriteLine("Validation attempt artifact output and final release gate contracts passed.");
    }

    private static int Position(string text, string value)
    {
        var index = text.IndexOf(value, StringComparison.Ordinal);
        SelfTest.Equal(true, index >= 0);
        return index;
    }
}
