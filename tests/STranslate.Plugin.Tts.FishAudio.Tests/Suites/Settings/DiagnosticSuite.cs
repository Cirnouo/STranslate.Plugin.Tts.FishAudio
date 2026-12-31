using System.Net;
using System.Net.Http;
using Microsoft.Extensions.Logging;
using STranslate.Plugin.Tts.FishAudio;
using STranslate.Plugin.Tts.FishAudio.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using static TestAssertions;

internal static class DiagnosticSuite
{
    internal static void ClipboardFailures()
    {
        const string secret = "private-clipboard-text";
        var logger = new TestLogger();
        var snackbar = new TestSnackbar();
        var settings = new Settings();
        var context = ContextProxy.CreateContext(settings: settings, snackbar: snackbar, logger: logger);
        string? value = null;
        using var vm = new SettingsViewModel(context, settings, null, null,
            readClipboard: () => value ?? throw new InvalidOperationException(secret));
        vm.VoiceIdInput = "1234";
        vm.PasteApiKeyCommand.Execute(null);
        vm.PasteVoiceIdCommand.Execute(null);
        AssertEqual(("", "1234"), (vm.ApiKey, vm.VoiceIdInput), "Clipboard failure preserves both inputs");
        AssertEqual(2, snackbar.ErrorCount, "Each click gets one failure");
        AssertEqual("STranslate_Plugin_Tts_FishAudio_Clipboard_ReadFailed", snackbar.LastError, "Explain what could not be read");
        AssertEqual(false, logger.Contains(secret), "Host errors never contain clipboard contents");
        value = "  key-value  ";
        vm.PasteApiKeyCommand.Execute(null);
        AssertEqual("key-value", settings.ApiKey, "A successful paste trims outer whitespace");
        value = "   ";
        vm.PasteApiKeyCommand.Execute(null);
        vm.PasteVoiceIdCommand.Execute(null);
        AssertEqual(("key-value", "1234"), (settings.ApiKey, vm.VoiceIdInput), "Blank input cannot erase an existing draft");
        value = "11111111111111111111111111111111";
        vm.PasteVoiceIdCommand.Execute(null);
        AssertEqual(value, vm.VoiceIdInput, "Valid ID paste only updates the draft");
    }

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
