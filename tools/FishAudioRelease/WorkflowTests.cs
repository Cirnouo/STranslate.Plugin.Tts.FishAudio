using System.Text.RegularExpressions;

namespace FishAudioRelease;

internal static class WorkflowTests
{
    internal static void Run(string root)
    {
        var validation = File.ReadAllText(Path.Combine(root, ".github", "workflows", "validation.yml")).Replace("\r\n", "\n");
        var coverage = File.ReadAllText(Path.Combine(root, ".github", "workflows", "coverage.yml")).Replace("\r\n", "\n");
        var release = File.ReadAllText(Path.Combine(root, ".github", "workflows", "dotnet.yml")).Replace("\r\n", "\n");
        // ReleaseChecks binds the upload to one Validation attempt, never to a promotion dispatch.
        var coverageTitle = coverage[Position(coverage, "run-name:")..Position(coverage, "\non:")];
        SelfTest.Equal(true, coverageTitle.Contains("github.event_name == 'workflow_run'", StringComparison.Ordinal) &&
            coverageTitle.Contains("format('Coverage for Validation {0} / {1}', github.event.workflow_run.id, github.event.workflow_run.run_attempt)", StringComparison.Ordinal) &&
            coverageTitle.Contains("format('Coverage for promotion {0}', github.sha)", StringComparison.Ordinal));
        SelfTest.Equal(true, coverage.Contains("workflow_dispatch:", StringComparison.Ordinal) &&
            coverage.Contains("workflow_run:", StringComparison.Ordinal) &&
            coverage.Contains("run: mise run ci:report", StringComparison.Ordinal));
        SelfTest.Equal(false, validation.Contains("workflow_call:", StringComparison.Ordinal));
        SelfTest.Equal(true, validation.Contains("run: mise run ci:package-artifact", StringComparison.Ordinal));
        SelfTest.Equal(true, validation.Contains("name: ${{ steps.package-artifact.outputs.name }}", StringComparison.Ordinal));
        SelfTest.Equal(false, File.Exists(Path.Combine(root, ".github", "workflows", "prepare-release.yml")));
        SelfTest.Equal(false, Regex.IsMatch(release, @"(?m)^  (?:push|pull_request|release):"));
        SelfTest.Equal(true, release.Contains("workflow_dispatch:", StringComparison.Ordinal) &&
            release.Contains("workflow_run:", StringComparison.Ordinal) && release.Contains("workflows: [Validation]", StringComparison.Ordinal));
        SelfTest.Equal(true, release.Contains("github.event.workflow_run.head_repository.id == github.event.repository.id", StringComparison.Ordinal) &&
            release.Contains("github.event.workflow_run.head_sha == github.sha", StringComparison.Ordinal));
        SelfTest.Equal(true, validation.Contains("PR_TITLE: ${{ github.event.pull_request.title }}", StringComparison.Ordinal));
        SelfTest.Equal(true, validation.Contains("run: mise run ci:commits", StringComparison.Ordinal));
        SelfTest.Equal(true, validation.Contains("PR_BASE: ${{ github.event.pull_request.base.sha }}", StringComparison.Ordinal));
        SelfTest.Equal(true, validation.Contains("PR_HEAD: ${{ github.event.pull_request.head.sha }}", StringComparison.Ordinal));

        var gate = validation[Position(validation, "\n  build-test-package:")..];
        var canonical = Position(gate, "      - name: Canonicalize package container and verify unchanged payload identity");
        var upload = Position(gate, "      - name: Preserve exact verified release package");
        SelfTest.Equal(true, canonical < upload && gate[canonical..upload].Contains("run: mise run ci:canonicalize-package", StringComparison.Ordinal));
        SelfTest.Equal(true, gate[upload..].Contains("github.ref == 'refs/heads/main'", StringComparison.Ordinal));
        var prepare = release[Position(release, "\n  prepare:")..Position(release, "\n  draft:")];
        var draft = release[Position(release, "\n  draft:")..Position(release, "\n  publish:")];
        var publish = release[Position(release, "\n  publish:")..];
        SelfTest.Equal(true, prepare.Contains("github.event_name == 'workflow_dispatch' && github.ref == 'refs/heads/main'", StringComparison.Ordinal));
        SelfTest.Equal(true, Position(prepare, "run: mise run ci:prepare-release\n") < Position(prepare, "run: mise run ci:prepare-release-pr\n"));
        foreach (var section in new[] { draft, publish })
        {
            foreach (var text in new[] { "actions: read", "contents: write", "pull-requests: read", "github_token: ''",
                "persist-credentials: false", "GITHUB_TOKEN: ${{ github.token }}", "digest-mismatch: error",
                "path: ${{ runner.temp }}/release-input", "run-id: ${{ github.event.workflow_run.id }}",
                "name: verified-package-${{ github.sha }}-${{ github.event.workflow_run.id }}-${{ github.event.workflow_run.run_attempt }}" })
                SelfTest.Equal(true, section.Contains(text, StringComparison.Ordinal));
            SelfTest.Equal(true, Position(section, "run: mise run ci:prepare-release\n") < Position(section, "GITHUB_TOKEN:"));
        }
        SelfTest.Equal(true, draft.Contains("run: mise run ci:draft", StringComparison.Ordinal));
        SelfTest.Equal(true, publish.Contains("environment: release", StringComparison.Ordinal) &&
            publish.Contains("needs: draft", StringComparison.Ordinal) &&
            publish.Contains("REVIEW_RECEIPT: ${{ needs.draft.outputs.receipt }}", StringComparison.Ordinal) &&
            publish.Contains("run: mise run ci:publish", StringComparison.Ordinal));
        SelfTest.Equal(false, (validation + prepare + draft).Contains("run: mise run ci:publish", StringComparison.Ordinal));
        SelfTest.Equal(true, gate[upload..].Contains("uses: actions/upload-artifact@", StringComparison.Ordinal));
        SelfTest.Equal(true, Position(gate, "Require every validation prerequisite to succeed") < Position(gate, "Checkout exact validation commit"));
        SelfTest.Equal(true, Position(gate, "run: mise run ci:verify-reports") < Position(gate, "run: mise run build:release"));
        foreach (var job in new[] { "route", "supply-chain-security", "commit-messages", "regression" })
            SelfTest.Equal(true, gate.Contains($"needs.{job}.result != 'success'", StringComparison.Ordinal));
        SelfTest.Equal(true, gate.Contains("needs: [supply-chain-security, commit-messages, regression, route]", StringComparison.Ordinal));
        SelfTest.Equal(true, gate.Contains("actions: read", StringComparison.Ordinal));
        SelfTest.Equal(true, gate.Contains("github-token: ${{ github.token }}", StringComparison.Ordinal) &&
            gate.Contains("run-id: ${{ github.run_id }}", StringComparison.Ordinal) && gate.Contains("merge-multiple: false", StringComparison.Ordinal));
        SelfTest.Equal(false, validation.Contains("contents: write", StringComparison.Ordinal));
        Console.WriteLine("Validation attempt artifact output and final release gate contracts passed.");
    }

    private static int Position(string text, string value)
    {
        var index = text.IndexOf(value, StringComparison.Ordinal);
        SelfTest.Equal(true, index >= 0);
        return index;
    }
}
