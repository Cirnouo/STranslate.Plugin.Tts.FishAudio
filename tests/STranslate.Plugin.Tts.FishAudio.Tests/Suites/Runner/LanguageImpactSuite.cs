using System.Text;
using static TestAssertions;

internal static class LanguageImpactSuite
{
    internal static void Verify()
    {
        const string key = "STranslate_Plugin_Tts_FishAudio_Engine_Description";
        const string template = """
            <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                xmlns:sys="clr-namespace:System;assembly=mscorlib">
                <!-- keep literal readers -->
                <sys:String x:Key="Other" xml:space="preserve"> More</sys:String>
                <sys:String x:Key="STranslate_Plugin_Tts_FishAudio_Engine_Description">old</sys:String>
            </ResourceDictionary>
            """;
        static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
        var before = Bytes(template.ReplaceLineEndings("\n"));
        var after = template.Replace(">old<", ">模型说明<");
        var proof = LanguageImpact.OnlyNoticeChanged(before, Bytes(after.ReplaceLineEndings("\r\n")));
        AssertEqual(true, proof, "The same dictionary can have LF in Git and CRLF in a Windows checkout");
        AssertEqual(false, LanguageImpact.OnlyNoticeChanged(before, before) ||
            LanguageImpact.OnlyNoticeChanged(null, before) || LanguageImpact.OnlyNoticeChanged(before, [255]) ||
            LanguageImpact.OnlyNoticeChanged(before, new byte[RegressionChange.MaxContentBytes + 1]),
            "Missing, invalid, unchanged and oversized content cannot narrow selection");
        foreach (var broken in new[]
        {
            after.Replace("More", "Less"), after.Replace("keep literal readers", "edited comment"),
            after.Replace("Other", key), after.Replace(key, "Different"), after.Replace("x:Key", "Key"),
            after.Replace("mscorlib", "Other"), after.Replace("模型说明", "<![CDATA[plain]]>"),
            after.Replace("模型说明", "plain &amp; text"), after.Replace("模型说明", "{StaticResource Other}"),
            after.Replace("模型说明", "<sys:String>inner</sys:String>"), after.Replace("模型说明", "multi\nline"),
            after.Replace("模型说明", " "), after.Replace("模型说明", new string('x', 129)),
            after.Replace("</ResourceDictionary>", ""), "<!DOCTYPE ResourceDictionary>" + after
        })
            AssertEqual(false, LanguageImpact.OnlyNoticeChanged(before, Bytes(broken)) ||
                LanguageImpact.OnlyNoticeChanged(Bytes(broken), before), "Structural or mixed changes must expand coverage");

        const string folder = "STranslate.Plugin.Tts.FishAudio/Languages/";
        const string metadata = "repository.contract/ui-locales-have-complete-resources-and-metadata";
        const string popup = "popup.language-tags/overflow-keeps-language-row";
        var registry = RegressionCatalog.Create();
        var baseline = new string('a', 40);
        var notice = new RegressionChange(folder + "en.xaml", 'M', "100644", "100644", RegressionContent.ModelNotice);
        RegressionChange Edit(string path) => new(path, 'M', "100644", "100644");
        RegressionImpactSelection Select(params RegressionChange[] files) =>
            RegressionImpact.SelectChanges(registry, new(baseline, files));

        var edits = UiLocales.All.Select(locale => notice with { Path = folder + locale + ".xaml" }).ToArray();
        var selected = Select(edits);
        AssertEqual(true, !selected.ConservativeFallback && !selected.NoTestsSelected &&
            selected.RuleIds.SequenceEqual(["model-notice-text"]) &&
            registry.Where(item => item.Partition is "native-settings" or "native-input").All(item => selected.Ids.Contains(item.Id)) &&
            selected.Ids.IsSupersetOf([metadata, popup, "settings.guide/native-navigation",
                "repository.presentation/language-resources-match-api-key-rollback"]),
            "Retain both layout partitions, whole-page searches and literal consumers");
        var matrix = SettingsLayoutSuite.CreateModelNoticeCases().Select(item => item.Id).ToArray();
        AssertEqual(true, matrix.Length == UiLocales.All.Count * 2 * 3 && selected.Ids.IsSupersetOf(matrix) &&
            !selected.Ids.Contains("cards.layout/cold-construction"), "Keep the theme and DPI matrix without unrelated card layouts");
        var missingMatrix = registry.Where(item => !item.Id.StartsWith("settings.layout/s3-notices/", StringComparison.Ordinal)).ToArray();
        AssertEqual(true, RegressionImpact.SelectChanges(missingMatrix, new(baseline, [notice])).ConservativeFallback,
            "Other settings groups cannot conceal an absent notice matrix");
        AssertEqual(true, Select([.. edits, Edit("README.md"), Edit("CHANGELOG.md")]).Ids.SetEquals(selected.Ids),
            "Language selection already covers the release and overview readers");
        foreach (var locale in UiLocales.All)
            AssertEqual(true, Select(Edit(folder + locale + ".json")).Ids.SetEquals([metadata]),
                "Every registered locale metadata file has an exact reader");
        foreach (var uncertain in new[]
        {
            Edit(notice.Path), notice with { Status = 'D' }, notice with { NewMode = "120000" },
            notice with { Path = folder + "new.xaml" }, Edit(folder + "EN.json"), Edit("global.json")
        })
            AssertEqual(true, Select(notice with { Path = folder + "ja.xaml" }, uncertain).ConservativeFallback,
                "Every changed file needs independent evidence");
        var stale = registry.Where(item => item.Id != popup).ToArray();
        AssertEqual(true, RegressionImpact.SelectChanges(stale, new(baseline, [notice])).ConservativeFallback,
            "A missing cross-suite reader must expand the plan");
        var source = new RegressionSourceIdentity { Commit = baseline, Tree = baseline, Available = true, Fingerprint = "same" };
        AssertEqual(false, RegressionSource.MatchesSnapshot(source, new(baseline, [notice]), source,
            new(baseline, [Edit(notice.Path)])), "A lost content proof invalidates a repeated comparison");
    }
}
