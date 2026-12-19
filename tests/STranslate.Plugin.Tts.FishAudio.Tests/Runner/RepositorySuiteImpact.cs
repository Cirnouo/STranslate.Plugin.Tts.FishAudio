// Only audited contract suites qualify. Source scanners and catalog checks consume their text and registrations.
internal static class RepositorySuiteImpact
{
    private const string Folder = "tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/Repository/";
    private const string Readmes = "repository.presentation/translated-readmes-match-current-source-and-control-names";

    internal static RegressionDependency? ForEdit(RegressionChange file)
    {
        if (!file.IsRegularEdit) return null;
        return file.Path switch
        {
            Folder + "ArchitectureContractSuite.cs" => Contracts(
                "repository.architecture/api-key-validation-state-was-removed",
                "repository.architecture/main-delegates-initialization-to-lifecycle-coordinator",
                "repository.architecture/settings-view-model-splits-preview-and-cover-cache-responsibilities",
                "repository.architecture/settings-view-model-delegates-credit-refresh-workflow",
                "repository.architecture/settings-view-model-delegates-voice-discovery-workflow",
                "repository.architecture/settings-view-model-delegates-preview-refresh-workflow"),
            Folder + "PresentationContractSuite.cs" => Contracts(
                "repository.presentation/account-validation-card",
                "repository.presentation/settings-view-shows-persistent-credit-placeholder",
                "repository.presentation/language-resources-match-api-key-rollback",
                "repository.presentation/preview-failure-language-resources-are-complete",
                "repository.presentation/language-resources-describe-context-conditioning-consistency",
                Readmes),
            // ProjectReadmePaths is also consumed by presentation and document impact checks.
            Folder + "RepositoryContractSuite.cs" => Contracts(
                "repository.contract/ui-locales-have-complete-resources-and-metadata",
                "repository.contract/release112-metadata-is-complete",
                "repository.contract/release111-metadata-is-complete",
                "repository.contract/release110-metadata-is-complete",
                "repository.contract/manifest-version",
                "repository.contract/plugin-sdk-version",
                "repository.contract/release-output-is-isolated-from-debug-artifacts",
                "repository.contract/release-build-uses-single-release-switch",
                Readmes, "runner.contracts/document-impact"),
            _ => null
        };
    }

    private static RegressionDependency Contracts(params string[] cases) =>
        new("repository-suite", ["repository", "runner"],
            [.. cases, "repository.ci/managed-entrypoints", "runner.contracts/catalog", "runner.contracts/impact",
             "runner.contracts/repository-suite-impact"]);
}
