using System.Net;
using System.Net.Http;
using Microsoft.Extensions.Logging;
using STranslate.Plugin.Tts.FishAudio;
using STranslate.Plugin.Tts.FishAudio.FishAudio;
using static TestAssertions;

internal static class DiagnosticSuite
{
    internal static void RedactedStatusAndLevels()
    {
        const string secret = "private-input?signature=not-for-logs";
        var logger = new TestLogger { MinimumLevel = LogLevel.Information };
        var context = ContextProxy.CreateContext(logger: logger);
        foreach (var (status, suffix) in new[]
        {
            (401, "ApiKey_Rejected"), (403, "Request_Forbidden"), (402, "Request_Payment"),
            (429, "Request_Limited"), (503, "Request_Server"), (408, "Request_Timeout"),
            (504, "Request_Timeout"), (400, "Voice_LookupFailed")
        })
        {
            var error = new InvalidOperationException(secret, new HttpRequestException(secret, null, (HttpStatusCode)status));
            AssertEqual("STranslate_Plugin_Tts_FishAudio_" + suffix,
                FishAudioRequestPolicy.GetUserFacingError(context, error), "Only trustworthy HTTP status controls the diagnosis");
            var log = new OperationLog(context, AudioOperation.Lookup);
            log.Started();
            log.Failed(error);
        }
        AssertEqual(8, logger.Count(LogLevel.Error), "Each failure has one diagnostic");
        AssertEqual(0, logger.Count(LogLevel.Debug), "The host suppresses debug events");
        AssertEqual(false, logger.Contains(secret), "Arguments and exceptions must be safe too");
        logger.MinimumLevel = LogLevel.Trace;
        var first = new OperationLog(context, AudioOperation.Search);
        var second = new OperationLog(context, AudioOperation.Search);
        first.Started();
        second.Started();
        first.Cancelled();
        second.Completed();
        var ids = logger.Messages.TakeLast(4).Select(message => message.Split("[op:")[1].Split(']')[0]).ToArray();
        AssertEqual(true, ids[0] != ids[1] && ids[0] == ids[2] && ids[1] == ids[3],
            "Overlapping operations keep distinct identifiers through cancellation and completion");
        AssertEqual(1, logger.Count(LogLevel.Information), "A successful manual query has a summary");
        logger.ThrowOnWrite = true;
        first.Failed(new System.IO.IOException(secret));
        using var offline = RuntimeOverrideScopes.OverrideNetworkAvailability(false);
        AssertEqual(false, FishAudioRequestPolicy.TryPreflightApiKey(context, secret, "Validation", false, out _),
            "A throwing host sink cannot mask the offline result");
    }
}
