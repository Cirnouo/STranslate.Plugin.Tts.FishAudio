namespace STranslate.Plugin.Tts.FishAudio.Configuration;

internal static class FishAudioModelPolicy
{
    internal const string S3ProModel = "s3-pro";
    internal const string Drama3Model = "drama-3";
    internal const string S21ProModel = "s2.1-pro";
    internal const string S2ProModel = "s2-pro";
    internal const string DefaultModel = S3ProModel;

    internal static IReadOnlyList<string> AvailableModels { get; } =
        Array.AsReadOnly(new[] { S3ProModel, Drama3Model, S21ProModel, S2ProModel });

    internal static bool IsSupported(string? model) =>
        AvailableModels.Contains(model, StringComparer.Ordinal);

    internal static bool IsRetired(string? model) =>
        model is "s1" or "s3-pro-free" or "s2.1-pro-free";

    internal static bool SupportsSamplingControls(string model) => model != S3ProModel;

    internal static bool SupportsNormalizeLoudness(string model) =>
        string.Equals(model, S3ProModel, StringComparison.Ordinal)
        || string.Equals(model, S21ProModel, StringComparison.Ordinal)
        || string.Equals(model, S2ProModel, StringComparison.Ordinal);
}
