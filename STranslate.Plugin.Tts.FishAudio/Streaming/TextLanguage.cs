using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Panlingo.LanguageIdentification.CLD2;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.FishAudio;

namespace STranslate.Plugin.Tts.FishAudio.Streaming;

internal static class TextLanguage
{
    internal const string Unknown = "und";

    // One detector per loaded plugin. The warm-up owns no host, service, credentials or user text.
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
        // All service instances in this plugin load share one detector. The wrapper
        // releases native results inside PredictLanguage, before returning to us.
        private static readonly Lock Gate = new();
        private static CLD2Detector? _detector;

        static OfflineDetector()
        {
            if (RuntimeInformation.ProcessArchitecture != Architecture.X64) return;
            _detector = new CLD2Detector();
            AssemblyLoadContext.GetLoadContext(typeof(TextLanguage).Assembly)!.Unloading += static _ =>
            {
                lock (Gate)
                {
                    _detector?.Dispose();
                    _detector = null;
                }
            };
        }

        internal static string Predict(string sample)
        {
            var line = sample.Replace('\r', ' ').Replace('\n', ' ');
            lock (Gate)
            {
                var language = _detector?.PredictLanguage(line).FirstOrDefault()?.Language;
                // CLD2 returns "un" when it lacks evidence. Never search lower
                // ranked predictions for a language with a configured voice.
                return language is null or "" or "un" ? Unknown : language;
            }
        }
    }
}
