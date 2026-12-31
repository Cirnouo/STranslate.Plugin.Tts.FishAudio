using Microsoft.Extensions.Logging;
using STranslate.Plugin.Tts.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.Presentation;
using System.IO;
using System.Text.Json;
using static ContextProxy;
using static TestAssertions;

internal static class HostPersistenceSuite
{
    internal static void RepairAmbiguousInput()
    {
        const string duplicate = """
            {
              "SchemaVersion": 4, "SelectedModel": "s2-pro",
              "VoiceId": "11111111111111111111111111111111", "VoiceId": "",
              "ReferenceId": "22222222222222222222222222222222",
              "CachedVoice": null, "CachedVoice": {}, "CachedModel": { "Title": "Outdated" },
              "FavoriteVoiceIds": ["33333333333333333333333333333333"], "FavoriteVoiceImportPending": true,
              "LanguageVoices": { "fr": { "VoiceId": "", "Unexpected": true } },
              "Guide": { "NewItem": 1, "Other": 2, "Broken": "x", "Duplicate": 0, "Duplicate": 1 }
            }
            """;
        var settings = JsonSerializer.Deserialize<Settings>(duplicate)!;
        AssertEqual(true, settings.NeedsCanonicalSave && !settings.IsReadOnly, "Only the ambiguous fields need repair");
        AssertEqual("", settings.VoiceId, "Ambiguous current assignments cannot resurrect an old voice");
        AssertEqual<CachedVoiceInfo?>(null, settings.CachedVoice, "Ambiguous current metadata cannot expose the legacy card");
        AssertEqual(false, settings.FavoriteVoiceImportPending, "A nonempty profile list owns its own membership");
        AssertEqual("33333333333333333333333333333333", settings.FavoriteVoiceIds.Single(), "Preserve the user's list");
        AssertEqual(1, settings.Guide.Items["NewItem"], "Preserve newer valid guide progress");
        AssertEqual(false, settings.Guide.Items.Keys.Any(key => key is "Other" or "Broken" or "Duplicate"),
            "Only unambiguous binary flags are imported");
        var reopened = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(settings))!;
        AssertEqual(false, reopened.NeedsCanonicalSave, "Repairs are stable");
        AssertEqual("", reopened.LanguageVoices["fr"].VoiceId, "A random preset survives cleanup");
        try { _ = JsonSerializer.Deserialize<Settings>("[]"); throw new Exception("Expected a JSON object"); }
        catch (JsonException) { }
    }

    internal static void DenyExpiredWrites()
    {
        var logger = new TestLogger();
        var context = CreateContext(logger: logger, settings: new Settings());
        var proxy = (ContextProxy)(object)context;
        var runtime = SettingsStore.Load(context, out var lease);
        SettingsStore.Commit(context, runtime, lease);
        int saves = proxy.SaveCount;
        SettingsStore.Save(context, runtime);
        AssertEqual(saves, proxy.SaveCount, "A public save cannot bypass leased publication");
        SettingsStore.Retire(runtime, lease);
        AssertEqual(false, SettingsStore.Save(context, runtime, lease), "An expired editor cannot save");
        AssertEqual(false, SettingsStore.TryUpdate(runtime, lease, () => throw new Exception("Unexpected stale edit")),
            "An expired editor cannot mutate memory");
        try { SettingsStore.Commit(context, runtime, lease); throw new Exception("Expected expired lease rejection"); }
        catch (InvalidOperationException) { }
        AssertEqual(saves, proxy.SaveCount, "No write reached the host");
        AssertEqual(true, logger.Contains(LogLevel.Debug, "lease"), "Skipped writes are diagnostic events");
    }

    internal static void InitializationSeverity()
    {
        using var offline = RuntimeOverrideScopes.OverrideNetworkAvailability(false);
        var sink = new TestLogger();
        var context = CreateContext(logger: sink);
        var proxy = (ContextProxy)(object)context;
        using var plugin = new Main();
        var failure = new IOException("private-profile-path");
        foreach (bool hasService in new[] { false, true })
        {
            if (hasService)
            {
                proxy.OnLoad = null;
                plugin.Init(context);
            }
            proxy.OnLoad = () => throw failure;
            try { plugin.Init(context); throw new Exception("Expected original host failure"); }
            catch (IOException error) { AssertEqual(true, ReferenceEquals(error, failure), "Preserve the storage exception"); }
            AssertEqual(1, sink.Count(LogLevel.Critical), "Only startup without an active service is fatal");
            AssertEqual(hasService ? 1 : 0, sink.Count(LogLevel.Error), "Replacement failure preserves the working service");
            AssertEqual(false, sink.Contains(failure.Message), "Host callback messages are private");
        }
    }

    internal static async Task CacheFailureRecoveryAsync()
    {
        var sink = new TestLogger();
        var snackbar = new TestSnackbar();
        var context = CreateContext(snackbar: snackbar, logger: sink);
        var error = new IOException("private-path");
        var stalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var owner = new CoverImageCacheDisplayManager(context, (_, _) => throw new NotSupportedException(),
            () => (++calls) switch { 1 => throw error, 2 => Task.FromException(error), 3 => stalled.Task, _ => Task.CompletedTask },
            null, action => action());
        var busy = false;
        var refreshes = 0;
        var sizes = 0;
        Task Clear() => owner.ClearAsync(value => busy = value, () => refreshes++, () => sizes++);
        await Clear();
        await Clear();
        AssertEqual(false, busy, "Both synchronous and asynchronous failures release the clear button");
        AssertEqual(2, snackbar.ErrorCount, "Each failure is reported exactly once");
        AssertEqual("STranslate_Plugin_Tts_FishAudio_ClearCache_Failed", snackbar.LastError, "Use safe localized feedback");
        var old = Clear();
        await Clear();
        stalled.SetException(error);
        await old.WaitAsync(RegressionExecution.Timeout);
        AssertEqual((false, 3, 1), (busy, refreshes, sizes), "Only the current owner refreshes controls");
        AssertEqual(2, snackbar.ErrorCount, "An obsolete clear cannot report errors to a newer operation");
        AssertEqual(false, sink.Contains(error.Message), "Private filesystem details cannot enter diagnostics");
    }
}
