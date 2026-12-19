using System.Globalization;

// Keep this map aligned with repository, presentation and tooling consumers.
internal static class DocumentImpact
{
    private const string Release110 = "repository.contract/release110-metadata-is-complete";
    private const string Release111 = "repository.contract/release111-metadata-is-complete";
    private const string Release112 = "repository.contract/release112-metadata-is-complete";
    private const string ReleaseSwitch = "repository.contract/release-build-uses-single-release-switch";
    private const string Translations = "repository.presentation/translated-readmes-match-current-source-and-control-names";

    // Re-evaluate the recorded repository names in memory. Never read paths supplied by a report.
    internal static bool MatchesEmptyScope(RegressionSourceIdentity previous, string[]? edits)
    {
        if (edits is not { Length: > 0 } || previous.DirtyAffectedIds is not [] || previous.DirtyRecommendedGroups is not [] ||
            previous.Commit is not { Length: 40 or 64 } commit || !commit.All(Uri.IsHexDigit) ||
            previous.Tree is not { } tree || tree.Length != commit.Length || !tree.All(Uri.IsHexDigit) ||
            previous.Fingerprint is not { Length: 64 } hash || !hash.All(Uri.IsHexDigit))
            return false;

        var rules = new SortedSet<string>(StringComparer.Ordinal);
        string? prior = null;
        foreach (var path in edits)
        {
            if (string.CompareOrdinal(prior, path) >= 0 || ForEdit(path) is not { Exempt: true } reviewed) return false;
            rules.Add(reviewed.Rule);
            prior = path;
        }
        return previous.DirtyRuleIds.Skip(1).SequenceEqual(rules);
    }

    internal static RegressionDependency? ForAddition(RegressionChange file)
    {
        const string prefix = "docs/references/provider-changes-";
        if (!file.IsRegularAddition || file.Path.Length != prefix.Length + 13 ||
            !file.Path.StartsWith(prefix, StringComparison.Ordinal) || !file.Path.EndsWith(".md", StringComparison.Ordinal) ||
            !DateOnly.TryParseExact(file.Path.AsSpan(prefix.Length, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out _)) return null;
        // The managed entrypoint contract enumerates the new path. This is never a zero-case decision.
        return new("provider-update-added", [], ["repository.ci/managed-entrypoints"]);
    }

    internal static RegressionDependency? ForEdit(string path) => path switch
    {
        // The repository entrypoint check observes names and file types, not the text of these files.
        ".github/CONTRIBUTING.md" => new("contributor-prose", [], [], Exempt: true),
        "docs/policies/csharp.md" => new("csharp-policy-prose", [], [], Exempt: true),
        "docs/specs/settings-and-model-policy.md" => new("settings-spec-prose", [], [], Exempt: true),
        "AGENTS.md" => new("contributor-instructions", [], [], Exempt: true),
        "docs/references/README.md" or "docs/references/audio-formats.md" or "docs/references/engine-catalog.md" or
        "docs/references/preview-assets.md" or "docs/references/provider-changes-2026-12-02.md" or
        "docs/references/tts-fields.md" or "docs/references/tts-http.md" or "docs/references/tts-websocket.md" or
        "docs/references/voices-detail.md" or "docs/references/voices-list.md" or "docs/references/wallet-credit.md" =>
            new("provider-reference-prose", [], [], Exempt: true),
        "docs/glossary.md" => new("glossary-prose", [], [], Exempt: true),
        "CHANGELOG.md" => new("release-history", [], [Release110, Release111, Release112]),
        "docs/adr/current/DD-046.md" => new("release112-decision", [], [Release112]),
        "docs/adr/current/DD-044.md" or "docs/adr/history/DD-045.md" => new("release111-decision", [], [Release111]),
        "docs/adr/current/DD-031.md" or "docs/adr/history/DD-036.md" or "docs/adr/history/DD-037.md" or
        "docs/adr/current/DD-038.md" or "docs/adr/current/DD-039.md" or "docs/adr/current/DD-040.md" =>
            new("release110-decision", [], [Release110]),
        "README.md" or "docs/README.zh-TW.md" or "docs/README.en.md" or "docs/README.ja.md" or
        "docs/README.ko.md" or "docs/README.ru.md" or "docs/README.tr.md" =>
            new("project-overview", [], [ReleaseSwitch, Translations]),
        "docs/user-guide/README.md" or "docs/user-guide/README.zh-TW.md" or "docs/user-guide/README.en.md" or
        "docs/user-guide/README.ja.md" or "docs/user-guide/README.ko.md" => new("user-guide", [], [Translations]),
        _ => null
    };
}
