using STranslate.Plugin;
using STranslate.Plugin.Tts.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.Model;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using static AsyncTestWait;
using static ContextProxy;
using static RuntimeOverrideScopes;
using static StaTestHost;
using static TestAssertions;

internal static class RepositoryContractSuite
{
    internal static void UiLocalesHaveCompleteResourcesAndMetadata()
    {
        const string prefix = "STranslate_Plugin_Tts_FishAudio_";
        var keyName = System.Xml.Linq.XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml");
        Dictionary<string, string> Load(string locale)
        {
            var root = System.Xml.Linq.XDocument.Load(FindRepoFile($"STranslate.Plugin.Tts.FishAudio/Languages/{locale}.xaml")).Root!;
            var entries = root.Elements().ToArray();
            AssertEqual(244, entries.Length, $"{locale} must define the full resource set without fallback");
            AssertEqual(true, entries.All(entry => entry.Name.LocalName == "String"
                && ((string?)entry.Attribute(keyName))?.StartsWith(prefix, StringComparison.Ordinal) == true
                && !string.IsNullOrWhiteSpace(entry.Value)), $"{locale} must have nonempty keyed string resources");
            AssertEqual(entries.Length, entries.Select(entry => (string)entry.Attribute(keyName)!).Distinct(StringComparer.Ordinal).Count(),
                $"{locale} must not have duplicate resource keys");
            return entries.ToDictionary(entry => (string)entry.Attribute(keyName)!, entry => entry.Value, StringComparer.Ordinal);
        }

        var english = Load("en");
        AssertEqual("Default voice", english[prefix + "Profile_Default"], "The fallback has a distinct menu label");
        AssertEqual("Add language", english[prefix + "Profile_Add"], "The menu can create an unassigned language");
        AssertEqual("Languages", english[prefix + "Search_Language"], "Search has a standalone language heading");
        AssertEqual("All", english[prefix + "Search_AllLanguages"], "The first tile omits the repeated group heading");
        AssertEqual("Select multiple", english[prefix + "Search_Multiple"], "The multi-select hint has an independent resource");
        string[] protectedTokens = ["S3 Pro", "S2", "Fish Audio", "API", "ID", "MP3", "kbps", "dB", "80+", "300"];
        foreach (var locale in UiLocales.All)
        {
            var resources = Load(locale);
            AssertEqual(true, string.Format(resources[prefix + "Search_ShowMoreFilters"], 13).Contains("13", StringComparison.Ordinal),
                $"{locale} identifies the number of hidden choices to assistive tools");
            AssertEqual(true, locale == "en" ? resources[prefix + "Search_SelectedFilters"] == "Selected filters"
                : resources[prefix + "Search_SelectedFilters"] != english[prefix + "Search_SelectedFilters"],
                $"{locale} names the filter indicator and popup in its own language");
            foreach (var key in new[] { "Tag", "Male", "Female", "MaleHint", "FemaleHint" })
                AssertEqual(true, resources.ContainsKey(prefix + "Search_" + key), $"{locale} provides the tag label or hint {key}");
            foreach (var key in new[] { "Unavailable", "Refresh", "Forbidden", "Timeout", "Failed" })
                AssertEqual(true, resources.ContainsKey(prefix + "Credit_" + key), $"{locale} provides the balance text {key}");
            foreach (var key in new[] { "AccountReady", "AccountRetry", "AccountNoSpeech", "AccountNoBilling",
                "AccountNoVoice", "AccountSpeechOnly",
                "VoiceFilters", "VoiceId", "VoiceLikes" })
                AssertEqual(true, resources.ContainsKey(prefix + "Guide_" + key), $"{locale} explains the active setup state {key}");
            foreach (var key in new[] { "Speech", "Balance", "Voice", "VoiceHint", "Missing" })
                AssertEqual(true, resources.ContainsKey(prefix + "Permission_" + key), $"{locale} identifies the missing permission");
            foreach (var key in new[] { "Show", "Granted", "Unknown", "Required", "Optional" })
                AssertEqual(false, resources.ContainsKey(prefix + "Permission_" + key),
                    $"{locale} only exposes confirmed missing permissions, without role labels or a disclosure switch");
            AssertEqual(false, resources[prefix + "Credit_Unavailable"] == resources[prefix + "Credit_NotLoaded"],
                $"{locale} distinguishes restricted billing from an unknown balance");
            var removal = string.Format(resources[prefix + "Search_Remove"], "FilterLabel");
            AssertEqual(1, Regex.Matches(removal, "FilterLabel").Count, $"{locale} identifies the filter to remove once");
            AssertEqual(false, resources[prefix + "Streaming_Incomplete"] == resources[prefix + "Streaming_Failed"],
                $"{locale} distinguishes incomplete speech from a generic synthesis failure");
            var example = string.Format(resources[prefix + "Model_Sampling"], "ModelName", "SettingTitle");
            AssertEqual(1, Regex.Matches(example, "ModelName").Count, $"{locale} names the selected model once");
            AssertEqual(1, Regex.Matches(example, "SettingTitle").Count, $"{locale} names the sampling setting once");
            AssertEqual(locale, resources[prefix + "Languages_UiLocale"].ToLowerInvariant(),
                "Each UI dictionary must explicitly identify its language-name culture");
            AssertEqual(true, english.Keys.Order(StringComparer.Ordinal).SequenceEqual(resources.Keys.Order(StringComparer.Ordinal)),
                $"{locale} must define exactly the English key set");
            using var metadata = JsonDocument.Parse(File.ReadAllText(FindRepoFile($"STranslate.Plugin.Tts.FishAudio/Languages/{locale}.json")));
            var properties = metadata.RootElement.EnumerateObject().ToArray();
            AssertEqual(true, properties.Select(property => property.Name).Order(StringComparer.Ordinal).SequenceEqual(new[] { "Description", "Name" }),
                $"{locale} metadata must contain only one Name and Description");
            AssertEqual(true, properties.All(property => property.Value.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(property.Value.GetString())), $"{locale} metadata must contain nonempty strings");
            AssertEqual("Fish Audio TTS", metadata.RootElement.GetProperty("Name").GetString(), "The plugin brand must remain unchanged");
            // The two added translations retain every source technical token and formatting boundary.
            if (locale is not ("ru" or "tr"))
                continue;
            foreach (var (key, value) in resources)
            {
                var source = english[key];
                foreach (var token in protectedTokens)
                    AssertEqual(Regex.Matches(source, Regex.Escape(token)).Count, Regex.Matches(value, Regex.Escape(token)).Count,
                        $"{locale}/{key} must preserve {token}");
                const string formatting = @"\{\d+[^}]*\}|%[sdif]|https?://\S+|\r?\n";
                AssertEqual(true, Regex.Matches(source, formatting).Select(match => match.Value)
                    .SequenceEqual(Regex.Matches(value, formatting).Select(match => match.Value)),
                    $"{locale}/{key} must preserve placeholders, URLs and newlines");
                AssertEqual(Regex.Match(source, @"^\s*").Value, Regex.Match(value, @"^\s*").Value, $"{locale}/{key} leading boundary");
                AssertEqual(Regex.Match(source, @"\s*$").Value, Regex.Match(value, @"\s*$").Value, $"{locale}/{key} trailing boundary");
            }
        }
    }

    internal static void Release112MetadataIsComplete()
    {
        var changelog = File.ReadAllText(FindRepoFile("CHANGELOG.md"));
        var unreleasedIndex = changelog.IndexOf("## [Unreleased]", StringComparison.Ordinal);
        var release112Index = changelog.IndexOf("## [1.1.2] - 2026-10-01", StringComparison.Ordinal);
        var release111Index = changelog.IndexOf("## [1.1.1] - 2026-09-01", StringComparison.Ordinal);
        AssertEqual(true, unreleasedIndex >= 0, "Changelog should retain the Unreleased heading");
        AssertEqual(true, release112Index > unreleasedIndex, "Changelog should contain the dated 1.1.2 release heading after Unreleased");
        AssertEqual(true, release111Index > release112Index, "Changelog should place 1.1.2 before 1.1.1");

        var releaseContent = changelog[release112Index..release111Index];
        foreach (var expectedChange in new[]
                 {
                     "### Fixed",
                     "sk-fish-",
                     "43",
                     "32 位小写十六进制",
                     "预检",
                     "https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/issues/1",
                 })
        {
            AssertEqual(true, releaseContent.Contains(expectedChange, StringComparison.Ordinal),
                $"1.1.2 changelog should record the compatibility fix: {expectedChange}");
        }

        var designDecision = File.ReadAllText(FindRepoFile(Path.Combine("docs", "adr", "current", "DD-046.md")));
        AssertEqual(true, designDecision.Contains("# DD-046:", StringComparison.Ordinal),
            "Design decisions should document dual-format API Key preflight");
    }

    internal static void Release111MetadataIsComplete()
    {
        var changelog = File.ReadAllText(FindRepoFile("CHANGELOG.md"));
        var unreleasedIndex = changelog.IndexOf("## [Unreleased]", StringComparison.Ordinal);
        var release111Index = changelog.IndexOf("## [1.1.1] - 2026-09-01", StringComparison.Ordinal);
        var release110Index = changelog.IndexOf("## [1.1.0] - 2026-07-24", StringComparison.Ordinal);
        AssertEqual(true, unreleasedIndex >= 0, "Changelog should retain the Unreleased heading");
        AssertEqual(true, release111Index > unreleasedIndex, "Changelog should contain the dated 1.1.1 release heading after Unreleased");
        AssertEqual(true, release110Index > release111Index, "Changelog should place 1.1.1 before 1.1.0");

        var releaseContent = changelog[release111Index..release110Index];
        foreach (var expectedChange in new[]
                 {
                     "从 2026-08-31 延长至 2026-11-30",
                     "2026-12-01T00:00:00Z",
                     "精简 README 构建说明和免费期提示",
                 })
        {
            AssertEqual(
                true,
                releaseContent.Contains(expectedChange, StringComparison.Ordinal),
                $"1.1.1 changelog should record net change: {expectedChange}");
        }

        var dd044Content = File.ReadAllText(FindRepoFile(Path.Combine("docs", "adr", "current", "DD-044.md")));
        AssertEqual(true, dd044Content.Contains("# DD-044:", StringComparison.Ordinal), "Current design decisions should retain DD-044");

        var dd045Content = File.ReadAllText(FindRepoFile(Path.Combine("docs", "adr", "history", "DD-045.md")));
        AssertEqual(true, dd045Content.Contains("# DD-045:", StringComparison.Ordinal), "Historical design decisions should retain DD-045");
        AssertEqual(true, dd045Content.Contains("2026-12-01T00:00:00Z", StringComparison.Ordinal), "Historical DD-045 should retain the extended free-model cutoff");
        AssertEqual(true, dd045Content.Contains("2026-11-30", StringComparison.Ordinal), "DD-045 should identify the last free UTC day");
        AssertEqual(true, dd045Content.Contains("DD-036", StringComparison.Ordinal), "DD-045 should identify the superseded cutoff decision");
    }

    internal static void Release110MetadataIsComplete()
    {
        var changelog = File.ReadAllText(FindRepoFile("CHANGELOG.md"));
        var releaseIndex = changelog.IndexOf("## [1.1.0] - 2026-07-24", StringComparison.Ordinal);
        var previousReleaseIndex = changelog.IndexOf("## [1.0.5]", StringComparison.Ordinal);
        AssertEqual(true, releaseIndex >= 0, "Changelog should retain the dated 1.1.0 release heading");
        AssertEqual(true, previousReleaseIndex > releaseIndex, "Changelog should place 1.1.0 before 1.0.5");

        var releaseContent = changelog[releaseIndex..previousReleaseIndex];
        AssertEqual(
            false,
            releaseContent.Contains("精简 README 构建说明和免费期提示", StringComparison.Ordinal),
            "Post-release README cleanup should not be added retroactively to 1.1.0");
        foreach (var expectedChange in new[]
                 {
                     "SchemaVersion=1",
                     "从 2026-07-24 延长至 2026-08-31",
                     "已选声音与搜索结果试听",
                     "30 秒刷新窗口",
                     "不再回退旧 URL",
                     "启动",
                     "余额行",
                     "试听音频 URL",
                     "封面缓存",
                     "15 秒超时",
                     "SettingsViewModel",
                     "原 AudioPlayer 完成",
                     "不会使用或影响新周期",
                     "Configuration、FishAudio、Lifecycle、Caching、Runtime 和 Presentation",
                     @".\build.ps1 -Release -Clean -Test",
                 })
        {
            AssertEqual(
                true,
                releaseContent.Contains(expectedChange, StringComparison.Ordinal),
                $"1.1.0 changelog should record net change: {expectedChange}");
        }
        AssertEqual(
            false,
            releaseContent.Contains("不会播放", StringComparison.Ordinal),
            "1.1.0 changelog should not claim that an old TTS operation cannot play after reinitialization");

        for (var decisionNumber = 36; decisionNumber <= 40; decisionNumber++)
        {
            var decisionFolder = decisionNumber is 36 or 37 ? "history" : "current";
            var decision = File.ReadAllText(FindRepoFile(Path.Combine(
                "docs", "adr", decisionFolder, $"DD-{decisionNumber:D3}.md")));
            AssertEqual(
                true,
                decision.Contains($"# DD-{decisionNumber:D3}:", StringComparison.Ordinal),
                $"Design decisions should retain DD-{decisionNumber:D3} after migration");
        }

        var dd031Content = File.ReadAllText(FindRepoFile(Path.Combine("docs", "adr", "current", "DD-031.md")));
        var dd036Content = File.ReadAllText(FindRepoFile(Path.Combine("docs", "adr", "history", "DD-036.md")));
        AssertEqual(
            true,
            dd031Content.Contains("DD-045", StringComparison.Ordinal),
            "DD-031 should retain the historical extension link");
        AssertEqual(
            true,
            dd036Content.Contains("2026-09-01T00:00:00Z", StringComparison.Ordinal),
            "Historical DD-036 should retain its superseded free-model cutoff");

        string[]? expectedResourceKeys = null;
        foreach (var locale in UiLocales.All)
        {
            var xaml = File.ReadAllText(FindRepoFile(Path.Combine(
                "STranslate.Plugin.Tts.FishAudio",
                "Languages",
                $"{locale}.xaml")));
            var resourceKeys = Regex.Matches(
                    xaml,
                    "x:Key=\"(?<key>STranslate_Plugin_Tts_FishAudio_[^\"]+)\"",
                    RegexOptions.CultureInvariant)
                .Select(match => match.Groups["key"].Value)
                .Order(StringComparer.Ordinal)
                .ToArray();

            expectedResourceKeys ??= resourceKeys;
            AssertEqual(
                true,
                expectedResourceKeys.SequenceEqual(resourceKeys, StringComparer.Ordinal),
                $"{locale}.xaml should define the same Fish Audio resource keys as zh-cn.xaml");
        }
    }

    internal static void PackageReferenceUsesSupportedSdk()
    {
        var project = File.ReadAllText(FindRepoFile(Path.Combine(
            "STranslate.Plugin.Tts.FishAudio",
            "STranslate.Plugin.Tts.FishAudio.csproj")));

        AssertEqual(
            true,
            project.Contains("<PackageReference Include=\"STranslate.Plugin\" Version=\"1.0.16\" />", StringComparison.Ordinal),
            "Plugin project should reference STranslate.Plugin SDK 1.0.16");
    }

    internal static void ReleaseOutputIsIsolatedFromDebugArtifacts()
    {
        var project = File.ReadAllText(FindRepoFile(Path.Combine(
            "STranslate.Plugin.Tts.FishAudio",
            "STranslate.Plugin.Tts.FishAudio.csproj")));

        AssertEqual(
            true,
            project.Contains("<OutputPath>..\\.artifacts\\Release\\</OutputPath>", StringComparison.Ordinal),
            "Release output should use its own directory so automatic packaging cannot include stale Debug artifacts");
    }

    internal static IEnumerable<string> ProjectReadmePaths => UiLocales.All.Select(locale => locale switch
    {
        "zh-cn" => "README.md",
        "zh-tw" => ".github/README.zh-TW.md",
        _ => $".github/README.{locale}.md",
    });

    internal static void ReleaseBuildUsesSingleReleaseSwitch()
    {
        var workflow = File.ReadAllText(FindRepoFile(Path.Combine(".github", "workflows", "dotnet.yml")));
        var validationWorkflow = File.ReadAllText(FindRepoFile(Path.Combine(".github", "workflows", "validation.yml")));
        const string recommendedCommand = "mise run test";
        AssertEqual(
            true,
            workflow.Contains("workflows: [Validation]", StringComparison.Ordinal) &&
            workflow.Contains("github.event.workflow_run.head_sha == github.sha", StringComparison.Ordinal) &&
            workflow.Contains("environment: release", StringComparison.Ordinal),
            "Release continues from the same successful main validation and requires an approval");
        AssertEqual(
            true,
            Regex.IsMatch(validationWorkflow, @"(?m)^\s+run: mise run build:release\r?$"),
            "The shared gate should build the current Release package after partition evidence verification");
        AssertEqual(
            true,
            validationWorkflow.Contains("run: mise run ci:regression", StringComparison.Ordinal) &&
            validationWorkflow.Contains("run: mise run ci:collect-evidence", StringComparison.Ordinal) &&
            validationWorkflow.Contains("run: mise run ci:verify-reports", StringComparison.Ordinal) &&
            validationWorkflow.Contains("run: mise run ci:job-attempts", StringComparison.Ordinal),
            "Shared CI validation executes complete partitions and verifies their attempt evidence");
        AssertEqual(
            false,
            Regex.IsMatch(validationWorkflow, @"(?m)^\s+run: mise run test\r?$"),
            "The final gate must consume complete partition evidence without repeating the monolithic regression run");
        AssertEqual(
            false,
            (workflow + validationWorkflow).Contains("-Configuration", StringComparison.Ordinal),
            "Release workflow should not use the removed -Configuration parameter");

        foreach (var relativePath in ProjectReadmePaths)
        {
            var readme = File.ReadAllText(FindRepoFile(relativePath));
            AssertEqual(
                true,
                readme.Contains(recommendedCommand, StringComparison.Ordinal),
                $"{relativePath} should document the recommended Release build command");
            AssertEqual(
                false,
                readme.Contains("-Configuration", StringComparison.Ordinal),
                $"{relativePath} should not document the removed -Configuration parameter");
            AssertEqual(
                false,
                readme.Contains(".artifacts", StringComparison.Ordinal),
                $"{relativePath} should not describe internal build-cleanup directories");
        }

        foreach (var relativePath in new[]
                 {
                     "README.md",
                     ".github/README.zh-TW.md",
                 })
        {
            var readme = File.ReadAllText(FindRepoFile(relativePath));
            AssertEqual(
                false,
                readme.Contains("（UTC 全日可用）", StringComparison.Ordinal),
                $"{relativePath} should omit the verbose UTC all-day note from the free-model tip");
        }
    }
}
