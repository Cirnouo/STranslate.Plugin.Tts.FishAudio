using Microsoft.Extensions.Logging;
using System.Diagnostics;

namespace STranslate.Plugin.Tts.FishAudio.FishAudio;

// Never accept provider strings, request bodies, credentials, paths or exception objects as log fields.
internal enum AudioOperation { Validation, Credit, Lookup, Search, Preview, Cache, Save, Favorites, Clipboard }

internal readonly struct OperationLog(IPluginContext context, AudioOperation operation)
{
    private static long _lastId;
    private readonly long _id = Interlocked.Increment(ref _lastId);
    private readonly long _started = Stopwatch.GetTimestamp();

    internal long Id => _id;
    internal void Started() => Record(LogLevel.Debug, "started");
    internal void Completed() => Record(operation is AudioOperation.Validation or AudioOperation.Search or AudioOperation.Lookup
        ? LogLevel.Information : LogLevel.Debug, "completed");
    internal void RetryingAnonymously(Exception denial) => Record(LogLevel.Debug, "retry-anonymous", denial);
    internal void Cancelled() => Record(LogLevel.Trace, "cancelled");
    internal void Failed(Exception error, bool recoverable = false) =>
        Record(recoverable ? LogLevel.Warning : LogLevel.Error, "failed", error);

    private void Record(LogLevel level, string phase, Exception? error = null)
    {
        try
        {
            var logger = context.Logger;
            if (logger?.IsEnabled(level) != true) return;
            logger.Log(level,
                "Fish Audio {Operation} {Phase} [op:{Id}] elapsed={ElapsedMs}ms status={Status} error={ErrorType}",
                operation, phase, _id, (long)Stopwatch.GetElapsedTime(_started).TotalMilliseconds,
                error is null ? null : (int?)FishAudioRequestPolicy.Status(error), error?.GetType().Name);
            if (error is PlatformAccessException denial && logger.IsEnabled(LogLevel.Debug))
                logger.LogDebug("Fish Audio {Operation} denied [op:{Id}] reason={Reason}", operation, _id, denial.Reason);
        }
        catch { /* A host logger must never change the user-visible outcome. */ }
    }
}
