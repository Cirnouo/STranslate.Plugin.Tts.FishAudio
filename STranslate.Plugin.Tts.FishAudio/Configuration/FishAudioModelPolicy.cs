namespace STranslate.Plugin.Tts.FishAudio.Configuration;

internal static class FishAudioModelPolicy
{
    private const string RetiredS21ProFreeModel = "s2.1-pro-free";
    internal const string S3ProFreeModel = "s3-pro-free";
    internal const string S3ProModel = "s3-pro";
    internal const string Drama3Model = "drama-3";
    internal const string S21ProModel = "s2.1-pro";
    internal const string S2ProModel = "s2-pro";
    internal const string S1Model = "s1";

    internal const string DefaultModel = S3ProFreeModel;

    internal static IReadOnlyList<string> AvailableModels { get; } =
        Array.AsReadOnly(new[] { S3ProFreeModel, S3ProModel, Drama3Model, S21ProModel, S2ProModel, S1Model });

    internal static bool IsSupported(string? model) =>
        AvailableModels.Contains(model, StringComparer.Ordinal);

    internal static bool IsRetired(string? model) =>
        string.Equals(model, RetiredS21ProFreeModel, StringComparison.Ordinal);

    private static readonly IReadOnlyList<string> FreeModelLatencies =
        Array.AsReadOnly(new[] { "normal", "balanced" });

    internal static IReadOnlyList<string> AvailableLatencies(string model) =>
        model == S3ProFreeModel ? FreeModelLatencies : SettingsNormalizer.Latencies;

    internal static string EffectiveLatency(string model, string latency) =>
        model == S3ProFreeModel && latency == "low" ? Settings.DefaultLatency : latency;

    internal static bool SupportsSamplingControls(string model) =>
        model is not (S3ProModel or S3ProFreeModel);

    internal static bool SupportsNormalizeLoudness(string model) =>
        string.Equals(model, S21ProModel, StringComparison.Ordinal)
        || string.Equals(model, S2ProModel, StringComparison.Ordinal);
}
