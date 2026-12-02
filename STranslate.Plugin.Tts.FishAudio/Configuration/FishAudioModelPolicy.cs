namespace STranslate.Plugin.Tts.FishAudio.Configuration;

internal static class FishAudioModelPolicy
{
    private const string RetiredS21ProFreeModel = "s2.1-pro-free";
    internal const string Drama3Model = "drama-3";
    internal const string S21ProModel = "s2.1-pro";
    internal const string S2ProModel = "s2-pro";
    internal const string S1Model = "s1";

    internal const string DefaultModel = S21ProModel;

    internal static IReadOnlyList<string> AvailableModels { get; } =
        Array.AsReadOnly(new[] { Drama3Model, S21ProModel, S2ProModel, S1Model });

    internal static bool IsSupported(string? model) =>
        AvailableModels.Contains(model, StringComparer.Ordinal);

    internal static bool IsRetired(string? model) =>
        string.Equals(model, RetiredS21ProFreeModel, StringComparison.Ordinal);

    internal static bool SupportsNormalizeLoudness(string model) =>
        string.Equals(model, S21ProModel, StringComparison.Ordinal)
        || string.Equals(model, S2ProModel, StringComparison.Ordinal);
}
