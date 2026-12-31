using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Playback;
using STranslate.Plugin.Tts.FishAudio.Streaming;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using System.Text.Json;
using static ContextProxy;
using static TestAssertions;

internal static class OpusSettingsSuite
{
    internal static void MigrationAndReadback()
    {
        static Settings Read(string json) => JsonSerializer.Deserialize<Settings>(json)!;
        foreach (var version in Enumerable.Range(0, 6))
        {
            var format = version % 2 == 0 ? "pcm" : "mp3";
            var saved = Read($$"""{"SchemaVersion":{{version}},"SelectedModel":"s2-pro","AudioFormat":"{{format}}","Mp3Bitrate":64,"FavoriteVoiceIds":[]}""");
            var context = CreateContext(settings: saved);
            var proxy = (ContextProxy)(object)context;
            var runtime = SettingsStore.Load(context, out var lease);
            try
            {
                AssertEqual(version, runtime.SourceSchemaVersion, "Keep the original input version through staging");
                AssertEqual((format, 64, -1000), (runtime.AudioFormat, runtime.Mp3Bitrate, runtime.OpusBitrate),
                    "Adding Opus preserves both existing formats and their remembered MP3 bitrate");
                SettingsStore.Commit(context, runtime, lease);
                AssertEqual(1, proxy.SaveCount, "Advance the schema once");
                var reopened = Read(JsonSerializer.Serialize(proxy.Settings));
                AssertEqual(6, reopened.SourceSchemaVersion, "Save the new version before reading back");
                AssertEqual(false, reopened.NeedsCanonicalSave, "Second load requires no further upgrade");
                AssertEqual((format, 64, -1000), (reopened.AudioFormat, reopened.Mp3Bitrate, reopened.OpusBitrate), "Stable reopen");
            }
            finally { SettingsStore.Retire(runtime, lease); }
        }
        foreach (var invalid in new[] { "0", "24000", "null", "true", "24,\"OpusBitrate\":32" })
        {
            var read = Read($$"""{"SchemaVersion":6,"AudioFormat":"opus","OpusBitrate":{{invalid}},"Mp3Bitrate":192}""");
            SettingsNormalizer.Normalize(read);
            AssertEqual(("opus", 192, -1000), (read.AudioFormat, read.Mp3Bitrate, read.OpusBitrate), "Repair only malformed Opus preference");
        }
    }

    internal static void SwitchingAndRollback()
    {
        var context = CreateContext(settings: new Settings { SelectedModel = "s2-pro", AudioFormat = "mp3", Mp3Bitrate = 128 });
        var proxy = (ContextProxy)(object)context;
        var runtime = SettingsStore.Load(context, out var lease);
        try
        {
            SettingsStore.Commit(context, runtime, lease);
            using var vm = new SettingsViewModel(context, runtime, null, null, settingsWriteLease: lease);
            vm.AudioFormat = "opus";
            AssertEqual(-1000, vm.OpusBitrate, "First Opus selection defaults to automatic");
            vm.OpusBitrate = 48;
            vm.AudioFormat = "pcm";
            vm.AudioFormat = "mp3";
            AssertEqual(128, vm.Mp3Bitrate, "Changing Opus bitrate preserves the MP3 selection");
            vm.AudioFormat = "opus";
            AssertEqual(48, vm.OpusBitrate, "Opus restores its own choice");
            var json = JsonSerializer.Serialize(proxy.Settings);
            var restarted = JsonSerializer.Deserialize<Settings>(json)!;
            AssertEqual(("opus", 128, 48), (restarted.AudioFormat, restarted.Mp3Bitrate, restarted.OpusBitrate), "Reopen independent bitrates");
            proxy.OnSave = () => throw new IOException("controlled write failure");
            vm.OpusBitrate = 64;
            AssertEqual(48, vm.OpusBitrate, "A throwing write must restore the displayed Opus choice");
            proxy.OnSave = null;
            proxy.LoadSettings = () => JsonSerializer.Deserialize<Settings>(json)!;
            vm.AudioFormat = "mp3";
            AssertEqual("opus", vm.AudioFormat, "A swallowed write cannot change the displayed format");
            vm.OpusBitrate = 32;
            AssertEqual(48, vm.OpusBitrate, "Readback protects an Opus-only change");
            AssertEqual(json, JsonSerializer.Serialize(runtime), "Retain the published preferences on both failures");
        }
        finally { SettingsStore.Retire(runtime, lease); }
    }

    internal static async Task WireFormatAsync()
    {
        foreach (var (format, kbps, expected) in new[]
        {
            ("pcm", 48, 0), ("mp3", 48, 128), ("opus", -1000, -1000),
            ("opus", 24, 24000), ("opus", 32, 32000), ("opus", 48, 48000), ("opus", 64, 64000),
        })
        {
            var settings = CreateTtsSettings("s2-pro");
            settings.AudioFormat = format;
            settings.OpusBitrate = kbps;
            var snapshot = new SynthesisRequest(settings);
            settings.OpusBitrate = 32;
            using var request = SynthesisHttp.CreateRequest(snapshot, "Preview");
            using var json = JsonDocument.Parse(await request.Content!.ReadAsByteArrayAsync());
            var root = json.RootElement;
            AssertEqual(format, root.GetProperty("format").GetString(), "Exact selected format");
            AssertEqual(format == "opus" ? 48000 : 44100, root.GetProperty("sample_rate").GetInt32(), "Format-specific rate");
            AssertEqual(format == "opus", root.TryGetProperty("opus_bitrate", out var opus), "Opus bitrate membership");
            AssertEqual(format == "mp3", root.TryGetProperty("mp3_bitrate", out var mp3), "MP3 bitrate membership");
            if (format == "opus") AssertEqual(expected, opus.GetInt32(), "Only explicit Opus bitrates convert to bps");
            if (format == "mp3") AssertEqual(expected, mp3.GetInt32(), "MP3 retains kbps");
        }
    }

    internal static async Task HttpPlaybackAsync()
    {
        foreach (var valid in new[] { true, false })
        {
            var http = new SynthesisHttpDouble("audio/opus");
            using var client = http.CreateClient();
            var output = new StreamingAudioOutputDouble();
            var logger = new TestLogger();
            using var session = new HttpStreamingTtsSession(client, () => new StreamingAudioPlayer(() => output),
                log: new StreamingLog(logger));
            var bytes = valid ? OpusSuite.Fixture() : "RIFF"u8.ToArray();
            foreach (var part in bytes.Chunk(3)) http.Body.Send(part);
            http.Body.Finish();
            using var guard = new CancellationTokenSource(RegressionExecution.Timeout);
            var operation = session.PlayAsync(HttpStreamingSuite.Request("opus"), "Preview", guard.Token);
            if (valid)
            {
                await AsyncTestWait.WaitUntilAsync(() => output.PlayedQueryCount > 0, "Short Opus fixture starts after EOS");
                AssertEqual(2976, output.BufferedBytes, "Only real samples after pre-skip and trim reach the ring");
                output.Read(2976);
                output.SetPlayed(2976);
                await operation.WaitAsync(RegressionExecution.Timeout);
            }
            else
            {
                AssertEqual(true, await HttpStreamingSuite.FailedAsync(operation) is InvalidDataException, "Reject an unknown wrapper");
                AssertEqual(0, output.InitCount, "Never play unknown bytes as PCM");
            }
            AssertEqual(1, http.Calls, "No automatic fallback");
            var detail = logger.Messages.Single(message => message.Contains("Ogg Opus headers"));
            AssertEqual(true, detail.Contains(valid ? "headers 2, decoded 1920 samples, pre-skip 312, end trim 120" : "headers 0, decoded 0"),
                "Report only verified Opus framing and the playback trim in samples");
            AssertEqual(logger.Messages.First().Split(' ')[2], detail.Split(' ')[2], "The decoder reports the synthesis request ID");
            AssertEqual(false, logger.Contains("Preview"), "No source text in decoder diagnostics");
        }
    }
}
