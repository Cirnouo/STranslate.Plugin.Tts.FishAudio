using Microsoft.Extensions.Logging;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using System.IO;
using System.Text.Json;
using static ContextProxy;
using static TestAssertions;

internal static class SettingsRollbackSuite
{
    internal static void RestoreFailedEdit()
    {
        foreach (var leased in new[] { true, false })
        {
            var logger = new TestLogger();
            var snackbar = new TestSnackbar();
            var context = CreateContext(snackbar: snackbar, logger: logger, settings: new Settings { SelectedModel = "s2-pro" });
            var proxy = (ContextProxy)(object)context;
            var lease = default(SettingsWriteLease);
            var settings = leased ? SettingsStore.Load(context, out lease) : proxy.Settings;
            try
            {
                if (leased) SettingsStore.Commit(context, settings, lease);
                using var vm = new SettingsViewModel(context, settings, null, null, settingsWriteLease: leased ? lease : null);
                var baseline = JsonSerializer.Serialize(settings);
                var before = proxy.SaveCount;
                proxy.OnSave = () => throw new IOException("private-failure");
                Action[] edits =
                [
                    () => vm.Speed = 1.25, () => vm.Volume = -0.5,
                    () => vm.NormalizeLoudness = false, () => vm.Temperature = 0.5,
                    () => vm.TopP = 0.5, () => vm.SelectedLatency = "low",
                    () => vm.Normalize = false, () => vm.ConditionOnPreviousChunks = false,
                    () => vm.AudioFormat = "opus", () => vm.Mp3Bitrate = 192, () => vm.OpusBitrate = 48,
                    () => vm.ApiKey = "private-key"
                ];
                for (int index = 0; index < edits.Length; index++)
                {
                    edits[index]();
                    AssertEqual(index + 1, proxy.SaveCount - before, "Rolling back the bound value must not save it again");
                    AssertEqual(index + 1, snackbar.ErrorCount, "One diagnostic for each failed edit");
                    AssertEqual("STranslate_Plugin_Tts_FishAudio_Settings_SaveFailed", snackbar.LastError, "Use the local save error");
                    AssertEqual(baseline, JsonSerializer.Serialize(settings), "Playback cannot use an unsaved edit");
                    AssertEqual(baseline, JsonSerializer.Serialize(proxy.Settings), "Restore the host storage before another edit");
                    AssertEqual((1d, 0d, true, 0.7, 0.7), (vm.Speed, vm.Volume, vm.NormalizeLoudness, vm.Temperature, vm.TopP),
                        "Restore all synthesis controls to their persisted positions");
                    AssertEqual(("balanced", true, true), (vm.SelectedLatency, vm.Normalize, vm.ConditionOnPreviousChunks),
                        "Restore text and latency controls");
                    AssertEqual(("mp3", 128, -1000, ""), (vm.AudioFormat, vm.Mp3Bitrate, vm.OpusBitrate, vm.ApiKey),
                        "Retain both formats' rates and the original key");
                }
                AssertEqual(edits.Length, logger.Count(LogLevel.Error), "The host receives a single failure event per rejected edit");
                AssertEqual(false, logger.Contains("private-"), "Neither secret nor storage error is logged");
                proxy.OnSave = null;
                vm.Speed = 1.25;
                AssertEqual(1.25, proxy.Settings.Speed, "A successful edit after recovery remains writable");
            }
            finally { if (leased) SettingsStore.Retire(settings, lease); }
        }
    }
}
