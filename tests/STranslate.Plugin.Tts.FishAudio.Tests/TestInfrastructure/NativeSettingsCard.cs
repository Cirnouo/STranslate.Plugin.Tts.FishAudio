using iNKORE.UI.WPF.Modern.Controls;
using STranslate.Plugin.Tts.FishAudio.View;

// Keep the library's original pointer tracking for the entire native comparison.
internal sealed class NativeSettingsCard : IDisposable
{
    internal SettingsCard Card { get; } = new();

    public void Dispose() => SettingsCardPointerTracking.RemoveNativeTracking(Card);
}
