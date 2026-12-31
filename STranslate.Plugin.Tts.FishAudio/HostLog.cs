using Microsoft.Extensions.Logging;

namespace STranslate.Plugin.Tts.FishAudio;

// A missing or faulty host sink must never replace a storage, lookup or playback failure.
internal static class HostLog
{
    internal static ILogger? Get(IPluginContext context)
    {
        try { return context.Logger; }
        catch { return null; }
    }

    internal static void Write(IPluginContext context, Action<ILogger> write) => Write(Get(context), write);

    internal static void Write(ILogger? logger, Action<ILogger> write)
    {
        if (logger is null) return;
        try { write(logger); }
        catch { /* Logging is best effort. */ }
    }
}
