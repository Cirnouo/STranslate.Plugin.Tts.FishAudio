using FastTextNet;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.FishAudio;

namespace STranslate.Plugin.Tts.FishAudio.Streaming;

internal static class TextLanguage
{
    internal const string Unknown = "und";

    // One model per loaded plugin. The warm-up owns no host, service, credentials or user text.
    // Run the same bounded path as a real utterance so loading and first prediction stay off the UI.
    private static readonly Lazy<Task> WarmUp = new(() => Task.Run(static () =>
    {
        _ = SelectVoice(new Settings(), "The next train will arrive in a few minutes.", null);
    }));

    internal static Task WarmUpAsync() => WarmUp.Value;

    internal static void WarmUpIfConfigured(Settings settings)
    {
        if (settings.UsesLanguagePresets) _ = WarmUpAsync();
    }

    internal static string SelectVoice(Settings snapshot, string text, Func<string, string?>? detectLanguage)
    {
        var language = Detect(new StringStreamingTextSource(text), detectLanguage);
        return VoiceSearchOptions.PresetLanguages.Contains(language, StringComparer.Ordinal) &&
            snapshot.LanguageVoices.TryGetValue(language, out var profile)
            ? profile.VoiceId
            : snapshot.DefaultVoice.VoiceId;
    }

    internal static string Detect(IStreamingTextSource source, Func<string, string?>? detectLanguage = null)
    {
        var sample = StreamingTextReader.ReadLanguageSample(source);
        if (sample.Length == 0) return Unknown;
        try
        {
            var language = (detectLanguage ?? OfflineDetector.Predict)(sample);
            return language switch
            {
                "zh-Hans" or "zh-Hant" => "zh",
                null or "" => Unknown,
                _ => language,
            };
        }
        catch (Exception)
        {
            // A missing runtime or unusable model must not expose input or prevent
            // playback. Main checks the linked cancellation token before synthesis.
            return Unknown;
        }
    }

    private static class OfflineDetector
    {
        private const string LabelPrefix = "__label__";
        private static readonly Lazy<FastTextModel> Model = new(LoadModel);

        private static FastTextModel LoadModel()
        {
            using var stream = typeof(TextLanguage).Assembly.GetManifestResourceStream("lid.176.ftz")
                ?? throw new InvalidOperationException("Missing language identification model.");
            return FastTextModel.Load(stream);
        }

        internal static string Predict(string sample)
        {
            // Treat headings and body as one line. Score all 176 languages before
            // looking up any preset and decline weak predictions on short input.
            var results = Model.Value.Predict(sample.Replace('\r', ' ').Replace('\n', ' '), k: 1, threshold: 0.5f);
            if (results.Count == 0 || !results[0].Label.StartsWith(LabelPrefix, StringComparison.Ordinal))
                return Unknown;
            return results[0].Label[LabelPrefix.Length..];
        }
    }
}
