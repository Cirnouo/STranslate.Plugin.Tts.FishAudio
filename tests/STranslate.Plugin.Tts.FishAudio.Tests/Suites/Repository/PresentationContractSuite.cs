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

internal static class PresentationContractSuite
{
    internal static void SettingsViewRemovesApiKeyValidationUiAndUsesLatencyBars()
    {
        var xaml = File.ReadAllText(FindRepoFile(Path.Combine("STranslate.Plugin.Tts.FishAudio", "Presentation", "View", "SettingsView.xaml")));

        AssertEqual(false, xaml.Contains("ConfirmApiKeyCommand", StringComparison.Ordinal), "Settings view should not contain API Key confirm command");
        AssertEqual(false, xaml.Contains("ApiKeyStatusKind", StringComparison.Ordinal), "Settings view should not contain API Key validation status UI");
        AssertEqual(false, xaml.Contains("ApiKeyStatusText", StringComparison.Ordinal), "Settings view should not bind API Key validation status text");
        AssertEqual(false, xaml.Contains("STranslate_Plugin_Tts_FishAudio_ApiKey_Waiting", StringComparison.Ordinal), "Settings view should not show API Key waiting text");
        AssertEqual(false, xaml.Contains("STranslate_Plugin_Tts_FishAudio_ApiKey_Applied", StringComparison.Ordinal), "Settings view should not show API Key applied text");
        AssertEqual(false, xaml.Contains("<PasswordBox.Style>", StringComparison.Ordinal), "API Key PasswordBox should not override the theme style");
        AssertEqual(true, xaml.Contains("IsEnabled=\"{Binding IsApiKeyInputEnabled}\"", StringComparison.Ordinal), "API Key PasswordBox should bind enabled state without replacing its style");

        var latencyBarsIndex = xaml.IndexOf("x:Name=\"LatencyBars\"", StringComparison.Ordinal);
        AssertEqual(true, latencyBarsIndex >= 0, "Latency display should use the named three-bar icon");
        var latencyTextIndex = xaml.IndexOf("Text=\"{Binding LatencyText}\"", latencyBarsIndex, StringComparison.Ordinal);
        AssertEqual(true, latencyTextIndex > latencyBarsIndex, "Latency bars should appear before latency text");
        var latencyBarsXaml = xaml.Substring(latencyBarsIndex, latencyTextIndex - latencyBarsIndex);
        AssertEqual(3, CountOccurrences(latencyBarsXaml, "<Rectangle"), "Latency icon should contain exactly three rectangles");
        AssertEqual(3, CountOccurrences(latencyBarsXaml, "VerticalAlignment=\"Bottom\""), "All latency rectangles should align to the same bottom baseline");
        AssertEqual(false, latencyBarsXaml.Contains("Segoe MDL2 Assets", StringComparison.Ordinal), "Latency icon should not use the old font glyph");
    }

    internal static void SettingsViewShowsPersistentCreditPlaceholder()
    {
        var xaml = File.ReadAllText(FindRepoFile(Path.Combine("STranslate.Plugin.Tts.FishAudio", "Presentation", "View", "SettingsView.xaml")));
        const string placeholderKey = "STranslate_Plugin_Tts_FishAudio_Credit_NotLoaded";

        AssertEqual(
            true,
            xaml.Contains($"Text=\"{{DynamicResource {placeholderKey}}}\"", StringComparison.Ordinal),
            "The not-loaded credit state should use a persistent DynamicResource");
        AssertEqual(true, xaml.Contains("Binding=\"{Binding UserCredit}\" Value=\"\"", StringComparison.Ordinal), "The not-loaded placeholder should be driven by empty UserCredit state");
        AssertEqual(true, xaml.Contains("Text=\"{Binding UserCredit}\"", StringComparison.Ordinal), "Loaded credit should keep displaying the balance binding");
        AssertEqual(true, xaml.Contains("Text=\" $\"", StringComparison.Ordinal), "Loaded credit should keep displaying the dollar symbol");

        foreach (var locale in UiLocales.All)
        {
            var localeXaml = File.ReadAllText(FindRepoFile(Path.Combine(
                "STranslate.Plugin.Tts.FishAudio",
                "Languages",
                $"{locale}.xaml")));
            var match = Regex.Match(
                localeXaml,
                $"<sys:String\\s+x:Key=\"{placeholderKey}\">(?<value>[^<]+)</sys:String>",
                RegexOptions.CultureInvariant);
            AssertEqual(true, match.Success, $"{locale}.xaml should define {placeholderKey}");
            AssertEqual(false, string.IsNullOrWhiteSpace(match.Groups["value"].Value), $"{locale}.xaml should provide a complete credit placeholder");
        }
    }

    internal static void LanguageResourcesMatchApiKeyRollback()
    {
        foreach (var locale in UiLocales.All)
        {
            var xaml = File.ReadAllText(FindRepoFile(Path.Combine(
                "STranslate.Plugin.Tts.FishAudio",
                "Languages",
                $"{locale}.xaml")));

            AssertEqual(true, xaml.Contains("STranslate_Plugin_Tts_FishAudio_Network_Unavailable", StringComparison.Ordinal), $"{locale} should define network unavailable text");
            AssertEqual(true, xaml.Contains("STranslate_Plugin_Tts_FishAudio_Request_Timeout", StringComparison.Ordinal), $"{locale} should define timeout text");
            AssertEqual(false, xaml.Contains("STranslate_Plugin_Tts_FishAudio_ApiKey_NotVerified", StringComparison.Ordinal), $"{locale} should remove API Key not-verified text");
            AssertEqual(false, xaml.Contains("STranslate_Plugin_Tts_FishAudio_ApiKey_Waiting", StringComparison.Ordinal), $"{locale} should remove API Key waiting text");
            AssertEqual(false, xaml.Contains("STranslate_Plugin_Tts_FishAudio_ApiKey_Applied", StringComparison.Ordinal), $"{locale} should remove API Key applied text");
        }
    }

    internal static void PreviewFailureLanguageResourcesAreComplete()
    {
        var keys = new[]
        {
            "STranslate_Plugin_Tts_FishAudio_Preview_Unavailable",
            "STranslate_Plugin_Tts_FishAudio_Preview_PlaybackFailed",
            "STranslate_Plugin_Tts_FishAudio_Preview_RefreshFailed",
        };

        foreach (var locale in UiLocales.All)
        {
            var xaml = File.ReadAllText(FindRepoFile(Path.Combine("STranslate.Plugin.Tts.FishAudio", "Languages", $"{locale}.xaml")));
            foreach (var key in keys)
            {
                var match = Regex.Match(
                    xaml,
                    $"<sys:String\\s+x:Key=\"{Regex.Escape(key)}\">(?<value>[^<]+)</sys:String>",
                    RegexOptions.CultureInvariant);
                AssertEqual(true, match.Success, $"{locale}.xaml should define {key}");
                AssertEqual(false, string.IsNullOrWhiteSpace(match.Groups["value"].Value), $"{locale}.xaml should provide non-empty text for {key}");
            }
        }
    }

    internal static void LanguageResourcesDescribeContextConditioningConsistency()
    {
        var expectedDescriptions = new Dictionary<string, string>
        {
            ["zh-cn"] = "使用同一次合成音频的前序片段保持声音一致性，不会使用之前生成的其他音频",
            ["zh-tw"] = "使用同一次合成音訊的前序片段保持聲音一致性，不會使用先前產生的其他音訊",
            ["en"] = "Uses earlier chunks from the same synthesis to maintain voice consistency; it does not reference previously generated audio",
            ["ja"] = "同じ合成音声内の前のチャンクを使って声の一貫性を保ち、以前に生成した別の音声は参照しません",
            ["ko"] = "같은 합성 오디오 안의 앞선 조각을 사용해 보이스 일관성을 유지하며, 이전에 생성한 다른 오디오는 참조하지 않습니다",
            ["ru"] = "Использует предыдущие фрагменты этого же синтеза для согласованности голоса; аудио, созданное ранее в других запросах, не используется",
            ["tr"] = "Ses tutarlılığı için aynı sentezin önceki parçalarını kullanır; önceki isteklerde üretilen başka sesleri kullanmaz",
        };

        foreach (var (locale, expectedDescription) in expectedDescriptions)
        {
            var xaml = File.ReadAllText(FindRepoFile(Path.Combine(
                "STranslate.Plugin.Tts.FishAudio",
                "Languages",
                $"{locale}.xaml")));

            AssertEqual(
                true,
                xaml.Contains(expectedDescription, StringComparison.Ordinal),
                $"{locale} should describe context conditioning as same-synthesis voice consistency");
        }
    }

    internal static void TranslatedReadmesMatchCurrentSourceAndControlNames()
    {
        foreach (var relativePath in RepositoryContractSuite.ProjectReadmePaths)
        {
            var readme = File.ReadAllText(FindRepoFile(relativePath));
            AssertEqual(false, readme.Contains("s2-pro-free-promo.webp", StringComparison.Ordinal), $"{relativePath} should not reference the removed README promo image");
            AssertEqual(true, readme.Contains("> [!TIP]", StringComparison.Ordinal), $"{relativePath} should use the student credit tip callout");
            AssertEqual(false, readme.Contains("[!NOTE]", StringComparison.Ordinal), $"{relativePath} should not include the obsolete random voice note");
        }

        var guideLocales = new Dictionary<string, string>
        {
            ["README.md"] = "zh-cn",
            ["README.en.md"] = "en",
            ["README.zh-TW.md"] = "zh-tw",
            ["README.ja.md"] = "ja",
            ["README.ko.md"] = "ko",
        };

        foreach (var (fileName, locale) in guideLocales)
        {
            var guide = File.ReadAllText(FindRepoFile(Path.Combine("docs", "user-guide", fileName)));
            var resources = System.Xml.Linq.XDocument.Load(FindRepoFile(Path.Combine(
                "STranslate.Plugin.Tts.FishAudio", "Languages", $"{locale}.xaml")));
            var keyAttribute = System.Xml.Linq.XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml");
            var controlName = resources.Root!.Elements().Single(element =>
                (string?)element.Attribute(keyAttribute) == "STranslate_Plugin_Tts_FishAudio_ConditionOnPreviousChunks").Value;
            AssertEqual(true, guide.Contains(controlName, StringComparison.Ordinal),
                $"{fileName} user guide should use the localized context conditioning control name");
        }

        var koreanReadme = File.ReadAllText(FindRepoFile(Path.Combine("docs", "user-guide", "README.ko.md")));
        AssertEqual(true, koreanReadme.Contains("컨텍스트 연동", StringComparison.Ordinal), "Korean user guide should use the localized control name for context conditioning");
        AssertEqual(false, koreanReadme.Contains("컨텍스트 연결", StringComparison.Ordinal), "Korean user guide should not use a different context conditioning label");
    }

}
