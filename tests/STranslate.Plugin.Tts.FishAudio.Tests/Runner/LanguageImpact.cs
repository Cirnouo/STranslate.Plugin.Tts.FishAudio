using System.Text;
using System.Xml;
using System.Xml.Linq;

internal static class LanguageImpact
{
    private const string Folder = "STranslate.Plugin.Tts.FishAudio/Languages/";
    private const string Notice = "STranslate_Plugin_Tts_FishAudio_Engine_Description";
    private const string Opening = "<sys:String x:Key=\"" + Notice + "\">";
    private const string LocaleContract = "repository.contract/ui-locales-have-complete-resources-and-metadata";
    private static readonly XName Key = XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml");
    private static readonly XName Dictionary = XName.Get("ResourceDictionary", "http://schemas.microsoft.com/winfx/2006/xaml/presentation");
    private static readonly XName Resource = XName.Get("String", "clr-namespace:System;assembly=mscorlib");

    internal static bool IsDictionary(string path) => UiLocales.All.Any(locale => path == Folder + locale + ".xaml");

    internal static RegressionDependency? ForEdit(RegressionChange file)
    {
        if (!file.IsRegularEdit || !file.Path.StartsWith(Folder, StringComparison.Ordinal)) return null;
        if (UiLocales.All.Any(locale => file.Path == Folder + locale + ".json"))
            return new("language-metadata", [], [LocaleContract]);
        if (!IsDictionary(file.Path) || file.Content != RegressionContent.ModelNotice) return null;
        // The notice affects wrapping and scrolling below the model selector. Whole-view text searches,
        // guide navigation and source assertions are consumers even without a direct key reference.
        return new("model-notice-text",
            ["settings", "settings.layout/s3-notices", "input", "cards.ink", "lifecycle.activity-dispatcher", "numeric",
             "repository.contract", "repository.presentation", "repository.link"],
            [LocaleContract, "settings.guide/native-navigation", "settings.guide/narrow-host",
             "settings.layout/s3-model-controls-follow-capabilities",
             "settings.streaming/streaming-settings-ui-resources-are-complete",
             "repository.presentation/language-resources-match-api-key-rollback",
             "popup.language-tags/overflow-keeps-language-row"]);
    }

    internal static bool OnlyNoticeChanged(byte[]? before, byte[]? after)
    {
        var original = ReadNotice(before);
        var current = ReadNotice(after);
        return original is not null && current is not null && original.Text != current.Text &&
            original.Surroundings == current.Surroundings;
    }

    private sealed record NoticeEdit(string Text, string Surroundings);

    private static NoticeEdit? ReadNotice(byte[]? bytes)
    {
        if (bytes is not { Length: > 0 and <= RegressionChange.MaxContentBytes }) return null;
        try
        {
            // Compare raw surroundings too. Several tests inspect literal source, including comments.
            var raw = new UTF8Encoding(false, true).GetString(bytes).Replace("\r\n", "\n");
            var start = raw.IndexOf(Opening, StringComparison.Ordinal);
            if (start < 0 || start != raw.LastIndexOf(Opening, StringComparison.Ordinal)) return null;
            start += Opening.Length;
            var end = raw.IndexOf("</sys:String>", start, StringComparison.Ordinal);
            if (end <= start || end - start > 128) return null;
            var text = raw[start..end];
            if (string.IsNullOrWhiteSpace(text) || text.Any(c => char.IsControl(c) ||
                c is '<' or '>' or '&' or '{' or '}' or '\u2028' or '\u2029')) return null;

            using var input = new StringReader(raw);
            using var reader = XmlReader.Create(input, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = RegressionChange.MaxContentBytes
            });
            var root = XDocument.Load(reader, LoadOptions.PreserveWhitespace).Root;
            if (root is null || root.Name != Dictionary || root.Attributes().Any(a => !a.IsNamespaceDeclaration)) return null;
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in root.Elements())
            {
                var key = (string?)entry.Attribute(Key);
                if (entry.Name != Resource || string.IsNullOrEmpty(key) || !keys.Add(key) || entry.HasElements) return null;
                if (key == Notice && (entry.Attributes().Count() != 1 || entry.Value != text)) return null;
            }
            return keys.Contains(Notice) ? new(text, raw.Remove(start, text.Length)) : null;
        }
        catch (Exception error) when (error is XmlException or DecoderFallbackException) { return null; }
    }
}
