using System.Security.Cryptography;
using System.Text.Json;
using STranslate.Plugin.Tts.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.Streaming;
using static ContextProxy;
using static RuntimeOverrideScopes;
using static TestAssertions;

internal static class LanguageVoiceSuite
{
    internal const string CorpusPath = "docs/evidences/language-detection-2026-12-23/samples.txt";
    private const string EnglishVoice = "11111111111111111111111111111111";
    private const string ChineseVoice = "22222222222222222222222222222222";

    internal static Task LanguageSampleStopsAtFirstWindowAsync()
    {
        var prefix = "Title.\n" + new string('界', 92) + "𠀀";
        foreach (var tail in new[] { "a", new string('a', 1_000_000) })
        {
            var input = new StreamingTextSuite.ReadSentinelSource(prefix + tail, prefix.Length);
            string? sample = null;
            var result = TextLanguage.Detect(input, text => { sample = text; return "nl"; });
            AssertEqual(prefix, sample, "Use a full scalar window including the body and final surrogate pair");
            AssertEqual("nl", result, "Detection is independent of the preset list");
        }

        const string direction = "[Read the following in a gentle voice as though telling a bedtime story.]<whisper>";
        const string japanese = "おはようございます。";
        var markedUp = new StringStreamingTextSource(direction + japanese + "</whisper>");
        string? spoken = null;
        TextLanguage.Detect(markedUp, sample => { spoken = sample; return "ja"; });
        AssertEqual(japanese, spoken?.Trim(), "Discard directions and angle tags only in the detection copy");
        AssertEqual("ja", TextLanguage.Detect(markedUp), "A long English direction must not mask Japanese speech");

        var calls = 0;
        foreach (var start in new[] { new string(' ', 100), "[" + new string('x', 99), new string('!', 100),
            string.Concat(Enumerable.Repeat("🙂", 100)), "123 456", "<|speaker:0|>[whisper]", "<|phoneme_start|>abc<|phoneme_end|>" })
        {
            var source = new StreamingTextSuite.ReadSentinelSource(
                start.Length >= 100 ? start + "Readable tail" : start, start.Length);
            var result = TextLanguage.Detect(source, _ => { calls++; return "en"; });
            AssertEqual(TextLanguage.Unknown, result, "A window without spoken letters has no language");
        }
        AssertEqual(0, calls, "Empty samples must not initialize a model");
        return Task.CompletedTask;
    }

    internal static Task OfflineLanguageModelRecognizesFixedCorpusAsync()
    {
        var library = Path.Combine(AppContext.BaseDirectory, "runtimes", "win-x64", "native", "libcld2.dll");
        using var runtime = File.OpenRead(library);
        AssertEqual("EB5FB09627423B88107840D12C5D98CA511FB9E0FB5E22C3D2206C174972EF33",
            Convert.ToHexString(SHA256.HashData(runtime)), "Use the pinned CLD2 runtime and language data");
        var corpus = FindRepoFile(CorpusPath);
        var checkedSamples = 0;
        foreach (var line in File.ReadLines(corpus))
        {
            var parts = line.Split('|', 2);
            var expected = parts[0].Split('.')[0];
            if (expected is "example" or "ambiguous") continue;
            var actual = TextLanguage.Detect(new StringStreamingTextSource(parts[1]));
            AssertEqual(expected, actual, $"Offline first-window prediction for {parts[0]}");
            checkedSamples++;
        }
        AssertEqual(26, checkedSamples, "Exercise the 22 clear samples, Italian and three non-letter controls");
        AssertEqual(TextLanguage.Unknown, TextLanguage.Detect(new StringStreamingTextSource("OK")),
            "An unknown short selection should not force a language");
        return Task.CompletedTask;
    }

    internal static void OfflineHanSelections()
    {
        (string Text, string Language)[] cases =
        [
            ("请稍后再试", "zh"), ("欢迎回来", "zh"), ("稍後重試", "zh"),
            ("配置将在下次启动时生效", "zh"), ("手动调整配置", "zh"),
            ("東京大学", "ja"), ("株式会社", "ja"), ("東京大学です", "ja"),
            ("設定を確認 API", "ja"), ("안녕하세요 설정", "ko"),
            ("稍等一下", TextLanguage.Unknown),
        ];
        foreach (var (text, language) in cases)
            AssertEqual(language, TextLanguage.Detect(new StringStreamingTextSource(text)),
                $"Offline prediction for the short selection {text}");

        var settings = new Settings { VoiceId = EnglishVoice };
        settings.LanguageVoices["ja"] = new VoiceProfile();
        AssertEqual(EnglishVoice, TextLanguage.SelectVoice(settings, "请稍后再试", null),
            "An unconfigured Chinese selection uses the default");
        settings.LanguageVoices["zh"] = new VoiceProfile();
        AssertEqual(EnglishVoice, TextLanguage.SelectVoice(settings, "稍等一下", null),
            "When CLD2 abstains, keep the default even if another detector would predict Chinese");
        AssertEqual("", TextLanguage.SelectVoice(settings, "请稍后再试", null),
            "An explicitly random Chinese profile overrides the default");
    }

    internal static async Task OfflineHanVoiceOnWireAsync()
    {
        using var network = OverrideNetworkAvailability(false);
        var settings = CreateTtsSettings(FishAudioModelPolicy.S2ProModel);
        settings.LanguageVoices["en"] = new VoiceProfile { VoiceId = EnglishVoice };
        settings.LanguageVoices["zh"] = new VoiceProfile { VoiceId = ChineseVoice };
        var socket = new FishAudioSocketDouble();
        socket.OnSend = message =>
        {
            if (message.GetProperty("event").GetString() != "stop") return;
            socket.QueueAudio([1, 2]);
            socket.QueueFinish();
        };
        using var plugin = new Main(null, streamingSessionFactory: () =>
            new NativeStreamingTtsSession(_ => socket, () => new StreamingSessionSuite.SessionPlayerDouble()));
        plugin.Init(CreateContext(settings: settings));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        network.Set(true);

        // The v1.5.0 detector scored this unpunctuated selection as Norwegian above 0.5.
        const string text = "请稍后再试";
        await plugin.PlayAudioAsync(text).WaitAsync(RegressionExecution.Timeout);
        AssertEqual(1, socket.ConnectCount, "One selection must open one session");
        var start = socket.Sent.Single(m => m.GetProperty("event").GetString() == "start");
        AssertEqual(ChineseVoice, start.GetProperty("request").GetProperty("reference_id").GetString(),
            "The selected Chinese voice must reach the wire");
        var spoken = socket.Sent.Where(m => m.GetProperty("event").GetString() == "text");
        AssertEqual(text, string.Concat(spoken.Select(m => m.GetProperty("text").GetString())),
            "Classification must not add punctuation to the speech");
    }

    internal static void OfflineSamplesSelectSavedProfiles()
    {
        (string Code, string Text)[] samples =
        [
            ("hi", "आज मौसम बहुत अच्छा है और हम अपने दोस्तों के साथ पार्क में घूमने जा रहे हैं।"),
            ("id", "Saya ingin belajar bahasa Indonesia agar bisa berbicara dengan teman-teman saya."),
            ("tr", "Bugün hava çok güzel olduğu için arkadaşlarımla birlikte yürüyüşe çıkacağım."),
            ("vi", "Hôm nay thời tiết rất đẹp nên chúng tôi sẽ đi dạo trong công viên."),
            ("th", "วันนี้อากาศดีมาก เราจะไปเดินเล่นที่สวนสาธารณะด้วยกัน"),
            ("el", "Σήμερα ο καιρός είναι πολύ καλός και θα πάμε μια βόλτα στο πάρκο."),
            ("it", "Oggi è una bella giornata e vorrei fare una passeggiata nel parco con i miei amici."),
        ];
        var settings = new Settings { VoiceId = EnglishVoice };
        foreach (var (code, _) in samples)
            settings.LanguageVoices.Add(code, new VoiceProfile { VoiceId = (settings.LanguageVoices.Count + 1).ToString("x32") });

        var saved = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(settings))!;
        AssertEqual(false, saved.IsReadOnly, "Every language assignment must survive a settings reload");
        foreach (var (code, text) in samples)
        {
            AssertEqual(settings.LanguageVoices[code].VoiceId, TextLanguage.SelectVoice(saved, text, null),
                $"The bundled model selects the saved {code} voice from the text alone");
        }
    }

    internal static async Task LanguagePresetsSelectOneVoiceOnWireAsync()
    {
        using var network = OverrideNetworkAvailability(false);
        var settings = CreateTtsSettings(FishAudioModelPolicy.S2ProModel);
        AssertEqual(true, settings.AutoSelectVoice, "New services enable automatic voice selection");
        var defaultId = settings.VoiceId;
        settings.LanguageVoices["en"] = new VoiceProfile { VoiceId = EnglishVoice };
        settings.LanguageVoices["zh"] = new VoiceProfile { VoiceId = ChineseVoice };
        settings.LanguageVoices["ja"] = new VoiceProfile();
        var snackbar = new TestSnackbar();
        var sockets = new List<FishAudioSocketDouble>();
        string? detected = null;
        var calls = 0;
        using var plugin = new Main(null, streamingSessionFactory: CreateSession,
            detectLanguage: _ => { calls++; return detected; });
        plugin.Init(CreateContext(settings: settings, snackbar: snackbar));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        network.Set(true);

        (string? Language, string? Reference)[] cases =
        [
            ("en", EnglishVoice), ("zh", ChineseVoice), ("zh-Hans", ChineseVoice), ("zh-Hant", ChineseVoice),
            ("ja", null), ("fr", defaultId), ("nl", defaultId), (null, defaultId),
        ];
        var text = "[soft voice]<whisper>Heading.</whisper>\n" + new string('a', 100) + new string('文', 750);
        foreach (var (language, reference) in cases)
        {
            detected = language;
            var before = sockets.Count;
            await plugin.PlayAudioAsync(text).WaitAsync(RegressionExecution.Timeout);
            AssertEqual<string?>(null, snackbar.LastError, "Fake streaming should finish successfully");
            AssertEqual(before + 1, sockets.Count, "One playback creates only one synthesis session");
            AssertEqual(sockets.Count, calls, "Select a voice exactly once for each long input");
            var sent = sockets[^1].Sent;
            var body = sent.Single(message => Event(message) == "start").GetProperty("request");
            AssertEqual(reference is not null, body.TryGetProperty("reference_id", out var id),
                "A random preset omits reference_id even with a fixed default");
            if (reference is not null) AssertEqual(reference, id.GetString(), "Start should contain only the chosen voice");
            var segments = sent.Where(message => Event(message) == "text").ToArray();
            AssertEqual(true, segments.Length > 1, "The input must exercise multiple text windows");
            AssertEqual(text, string.Concat(segments.Select(m => m.GetProperty("text").GetString())),
                "Detection must preserve the complete text in order");
            AssertEqual(defaultId, settings.VoiceId, "Playback never changes the default assignment");
        }

        static string? Event(JsonElement message) => message.GetProperty("event").GetString();

        IStreamingTtsSession CreateSession()
        {
            var socket = new FishAudioSocketDouble();
            sockets.Add(socket);
            socket.OnSend = message =>
            {
                if (Event(message) == "flush") socket.QueueAudio([1, 2]);
                if (Event(message) == "stop") socket.QueueFinish();
            };
            return new NativeStreamingTtsSession(_ => socket, () => new StreamingSessionSuite.SessionPlayerDouble());
        }
    }

    internal static async Task DisabledPresetsSkipDetectionAsync()
    {
        using var network = OverrideNetworkAvailability(false);
        var settings = CreateTtsSettings(FishAudioModelPolicy.S2ProModel);
        settings.AutoSelectVoice = false;
        settings.LanguageVoices["en"] = new VoiceProfile { VoiceId = EnglishVoice };
        var session = new StreamingSessionDouble();
        var calls = 0;
        using var plugin = new Main(null, streamingSessionFactory: () => session,
            detectLanguage: _ => { calls++; return "en"; });
        plugin.Init(CreateContext(settings: settings));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        network.Set(true);
        await plugin.PlayAudioAsync("An English sentence.").WaitAsync(RegressionExecution.Timeout);
        AssertEqual(0, calls, "A saved preset stays inactive while auto selection is off");
        AssertEqual(settings.VoiceId, session.Request!.VoiceId, "Disabled detection uses the independent default");
        AssertEqual(EnglishVoice, settings.LanguageVoices["en"].VoiceId, "The inactive assignment survives playback");
    }

    internal static async Task NoPresetsSkipDetectionAsync()
    {
        using var network = OverrideNetworkAvailability(false);
        var settings = CreateTtsSettings(FishAudioModelPolicy.S2ProModel);
        settings.AutoSelectVoice = true;
        settings.VoiceId = "";
        var calls = 0;
        var socket = new FishAudioSocketDouble();
        socket.OnSend = m =>
        {
            if (m.GetProperty("event").GetString() != "stop") return;
            socket.QueueAudio([1, 2]);
            socket.QueueFinish();
        };
        using var plugin = new Main(null, streamingSessionFactory: () =>
            new NativeStreamingTtsSession(_ => socket, () => new StreamingSessionSuite.SessionPlayerDouble()),
            detectLanguage: _ => { calls++; return "en"; });
        plugin.Init(CreateContext(settings: settings));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        network.Set(true);
        await plugin.PlayAudioAsync("An unconfigured service.").WaitAsync(RegressionExecution.Timeout);
        AssertEqual(0, calls, "Services without language presets skip detection");
        AssertEqual(false, socket.Sent.First().GetProperty("request").TryGetProperty("reference_id", out _),
            "A random default omits reference_id");
    }

    internal static async Task LanguageSnapshotWaitsForRetirementAsync()
    {
        using var network = OverrideNetworkAvailability(false);
        var settings = CreateTtsSettings(FishAudioModelPolicy.S2ProModel);
        settings.AutoSelectVoice = true;
        settings.LanguageVoices["en"] = new VoiceProfile { VoiceId = EnglishVoice };
        var retiring = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = new StreamingSessionDouble
        {
            Handler = async (_, _, token) =>
            {
                try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
                finally { retiring.TrySetResult(); await release.Task; }
            },
        };
        var second = new StreamingSessionDouble();
        var third = new StreamingSessionDouble();
        var sessions = new Queue<StreamingSessionDouble>([first, second, third]);
        var calls = 0;
        using var plugin = new Main(null, streamingSessionFactory: () => sessions.Dequeue(),
            detectLanguage: _ => { calls++; return "en"; });
        plugin.Init(CreateContext(settings: settings));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var viewModel = plugin.GetOrCreateSettingsViewModel();
        network.Set(true);
        var previous = plugin.PlayAudioAsync("first");
        await first.Entered.Task.WaitAsync(RegressionExecution.Timeout);
        var next = plugin.PlayAudioAsync("second");
        try
        {
            await retiring.Task.WaitAsync(RegressionExecution.Timeout);
            AssertEqual(1, calls, "The replacement must wait for cleanup before detecting");
            AssertEqual(true, viewModel.RemoveVoiceProfile("en"), "Edit the live profile while the successor waits");
        }
        finally { release.TrySetResult(); }
        await StreamingEntrySuite.AssertCanceledAsync(previous);
        await next.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(EnglishVoice, second.Request!.VoiceId, "The waiting request retains the profile captured at entry");
        await plugin.PlayAudioAsync("third").WaitAsync(RegressionExecution.Timeout);
        AssertEqual(settings.VoiceId, third.Request!.VoiceId, "The next request sees the committed removal");
        AssertEqual(2, calls, "Only calls with a profile at entry run detection");
    }

    internal static async Task DetectionCancellationAndFailureAsync()
    {
        using var network = OverrideNetworkAvailability(false);
        using var cancellation = new CancellationTokenSource();
        var settings = CreateTtsSettings(FishAudioModelPolicy.S2ProModel);
        settings.AutoSelectVoice = true;
        settings.LanguageVoices["en"] = new VoiceProfile();
        var snackbar = new TestSnackbar();
        var logger = new TestLogger();
        var fallback = new StreamingSessionDouble();
        var failed = new StreamingSessionDouble { Handler = (_, _, _) => throw new IOException("transport") };
        var created = 0;
        var calls = 0;
        using var plugin = new Main(null, streamingSessionFactory: () => ++created == 1 ? fallback : failed,
            detectLanguage: sample =>
            {
                calls++;
                if (calls == 1) throw new InvalidOperationException(sample);
                if (calls == 2) cancellation.Cancel();
                return "en";
            });
        plugin.Init(CreateContext(settings: settings, snackbar: snackbar, logger: logger));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        network.Set(true);
        await StreamingEntrySuite.AssertCanceledAsync(plugin.PlayAudioAsync("pre-cancelled", new CancellationToken(true)));
        AssertEqual(0, calls, "Check cancellation before detection");
        const string input = "synthetic input used only for the privacy assertion";
        await plugin.PlayAudioAsync(input);
        AssertEqual(settings.VoiceId, fallback.Request!.VoiceId, "An unavailable detector uses the default voice");
        AssertEqual(false, logger.Contains(input), "Detector failures must not log the sample");
        await StreamingEntrySuite.AssertCanceledAsync(plugin.PlayAudioAsync("cancel during detection", cancellation.Token));
        AssertEqual(1, created, "Cancellation after detection must prevent creating another session");
        AssertEqual<string?>(null, snackbar.LastError, "Detection failure and cancellation are quiet");
        await plugin.PlayAudioAsync("one random preset");
        AssertEqual("", failed.Request!.VoiceId, "A sole random preset must override the fixed default");
        AssertEqual(2, created, "An attempted synthesis is never retried with another voice");
        AssertEqual("STranslate_Plugin_Tts_FishAudio_Streaming_Failed", snackbar.LastError,
            "Transport failure keeps its original reporting path");
    }
}
