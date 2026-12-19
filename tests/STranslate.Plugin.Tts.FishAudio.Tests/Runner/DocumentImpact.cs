// Only used for same-mode modifications to tracked regular files. Keep this map next to the selector
// and verify it against the real consumers in RepositoryContractSuite and PresentationContractSuite.
internal static class DocumentImpact
{
    private const string Release110 = "repository.contract/release110-metadata-is-complete";
    private const string Release111 = "repository.contract/release111-metadata-is-complete";
    private const string Release112 = "repository.contract/release112-metadata-is-complete";
    private const string ReleaseSwitch = "repository.contract/release-build-uses-single-release-switch";
    private const string Translations = "repository.presentation/translated-readmes-match-current-source-and-control-names";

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
