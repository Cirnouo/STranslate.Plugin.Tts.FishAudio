// Impact analysis identifies responsibilities. Only the selector resolves them against the current catalog.
internal sealed record RegressionDependency(string Rule, string[] Groups, string[] RequiredIds, bool Exempt = false)
{
    internal bool RequiresNativeViews { get; private init; }

    private const string Product = "STranslate.Plugin.Tts.FishAudio/";
    private const string StorageReader = "settings.storage/production-uses-settings-store-for-context-storage";
    private const string NativeTopP = "numeric.top-p/raw-settings-cannot-send-zero-through-http-or-native-payloads";

    internal static RegressionDependency Analyze(string path)
    {
        if (IsSharedInput(path)) return new("shared-input", [], []);
        if (path == LanguageVoiceSuite.CorpusPath)
            return new("language-corpus", [], ["streaming.text/offline-language-model-recognizes-fixed-corpus"]);
        if (path.StartsWith("docs/", StringComparison.Ordinal) || path.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
            return new("documentation-contracts", ["repository"], []);

        // Most suite files also supply helpers, generated cases or fixtures to other suites.
        // Keep those at full scope until their consumers are known.
        if (path == "tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/Popups/NativeKeyboardStateSuite.cs")
            return new("popup-shared", PopupGroups(),
                ["popup.keyboard-state/run", "repository.ci/managed-entrypoints", "runner.contracts/catalog"]);
        if (!path.StartsWith(Product, StringComparison.Ordinal)) return new("unclassified-path", [], []);

        var dependency = AnalyzeProduct(path[Product.Length..]);
        if (dependency is null) return new("unclassified-path", [], []);
        // A compiled settings view constructs controls from other features, including on inactive pages.
        if (path.StartsWith(Product + "Presentation/View/", StringComparison.Ordinal) ||
            path.StartsWith(Product + "Presentation/Converters/", StringComparison.Ordinal))
        {
            dependency = dependency with
            {
                RequiresNativeViews = true,
                RequiredIds = [.. dependency.RequiredIds, "settings.cards/release-unhosted-view", "settings.cards/release-hosted-view",
                    "lifecycle.initialization/reinitialized-settings-view-uses-new-context-and-settings"]
            };
        }
        // Constructing cards and restoring populated settings call BuildCoverUrl without an HTTP request.
        if (path == Product + "FishAudio/FishAudioApi.cs")
        {
            dependency = dependency with
            {
                RequiresNativeViews = true,
                RequiredIds = [.. dependency.RequiredIds, "settings.streaming/view-model-format-and-model-toggles-preserve-settings"]
            };
        }
        // Both model layout hosts initialize the plugin offline. Startup credit preflight still runs.
        if (path == Product + "FishAudio/FishAudioRequestPolicy.cs")
        {
            dependency = dependency with
            {
                RequiredIds = [.. dependency.RequiredIds, "settings.layout/s3-model-controls-follow-capabilities",
                    "settings.layout/s3-free-latency-remains-visible-after-model-switch"]
            };
        }
        // The storage contract recursively reads product C# even when no code calls it.
        return path.EndsWith(".cs", StringComparison.Ordinal)
            ? dependency with { RequiredIds = [.. dependency.RequiredIds, StorageReader] }
            : dependency;
    }

    private static string[] PopupGroups() => ["popup", "input.cursor", "voice.search-adjustment", "repository.presentation"];

    private static string[] PreviewGroups() => ["preview", "cards.avatar", "voice.favorites", "voice.credentials",
        "voice.credential-display", "voice.selection", "voice.language", "lifecycle.activity-dispatcher", "repository.architecture", "settings.guide"];

    // Full relative paths prevent a new file, nested build input or same-named leaf inheriting an exemption.
    private static RegressionDependency? AnalyzeProduct(string path) => path switch
    {
        "Presentation/PreviewAudioDownloader.cs" or "Presentation/NAudioPreviewAudioPlayer.cs" =>
            new("preview-ownership", PreviewGroups(), ["settings.guide/pending-preview"]),
        // Persisting a public favorite uses the URL policy to remember whether a preview is available.
        "Presentation/PreviewAudioUrlPolicy.cs" =>
            new("preview-url", [.. PreviewGroups(), "voice.favorite-cache"],
                ["settings.guide/pending-preview", "voice.favorite-cache/favorite-snapshots-persist-only-public-display-metadata"]),
        "Presentation/Converters/AvatarPreviewGlyphSizeConverter.cs" or "Presentation/Converters/AvatarPreviewRingConverter.cs" or
        "Presentation/Converters/ProgressToDashOffsetConverter.cs" =>
            new("avatar-presentation", ["cards.avatar", "preview", "repository.presentation", "settings.alignment", "cards.ink"],
                ["settings.alignment/run-all"]),
        "Presentation/View/VoiceHeaderPanel.cs" or "Presentation/View/VoiceDescriptionLine.cs" or
        "Presentation/Converters/VoiceDescriptionVisibilityConverter.cs" =>
            new("card-header-description", ["cards.layout", "cards.description", "cards.like", "cards.avatar",
                "input.settings/native/copy", "input.cursor", "repository.presentation"], []),
        "Presentation/View/NumericSlider.cs" =>
            new("numeric-input", ["numeric", "input.settings", "input.cursor", "settings.storage", "settings.layout",
                "settings.binding", "settings.alignment", "repository.presentation"], []),
        "Presentation/View/PopupMaterial.cs" or "Presentation/View/PopupNativeHeading.cs" or
        "Presentation/View/PopupScrollbarLane.cs" or "Presentation/View/PopupViewport.cs" or
        "Presentation/View/SearchAdjustmentControl.xaml" or "Presentation/View/SearchAdjustmentControl.xaml.cs" =>
            new("popup-shared", PopupGroups(), []),
        "Presentation/View/VoiceLanguageTags.xaml" or "Presentation/View/VoiceLanguageTags.xaml.cs" or
        "Presentation/View/VoiceLanguagePresentation.cs" or "Presentation/View/LanguageMoreButton.cs" or
        "Presentation/View/LanguageWrapPanel.cs" =>
            new("language-tags", ["popup", "input.cursor", "voice.language", "cards.layout", "cards.description",
                "cards.like", "repository.presentation"], []),
        "Streaming/FishAudioSocket.cs" or "Streaming/FishAudioStreamingProtocol.cs" or "Streaming/NativeStreamingTtsSession.cs" or
        "Streaming/StreamingTextReader.cs" or "Streaming/SynthesisRequest.cs" => StreamingRuntime(),
        "Playback/IncrementalMp3Decoder.cs" or "Playback/StreamingAudioContracts.cs" => Mp3Runtime(),
        "Streaming/StreamingActivity.cs" or "Streaming/StreamingContracts.cs" or
        "Playback/PcmStreamingDecoder.cs" or "Playback/StreamingAudioPlayer.cs" or
        "Playback/StreamingPcmBuffer.cs" or "Playback/WaveOutStreamingAudioOutput.cs" => PlaybackRuntime(),
        "FishAudio/FishAudioApi.cs" or "FishAudio/FishAudioRequestPolicy.cs" or "FishAudio/Models/ModelEntity.cs" or
        "FishAudio/Models/WalletCreditResponse.cs" =>
            // Account layout cases issue credit requests, including a zero balance returned as "0.00".
            new("voice-provider-cache", ["voice", "preview", "streaming", "playback", "settings.api-key", "settings.credit",
                "settings.validation", "numeric.top-p", "lifecycle", "cards.avatar", "repository.architecture", "settings.guide",
                "input.settings/native/copy", "settings.proxy", "popup", "cards.creation-date", "input.clear", "input.page-entry"],
                ["settings.validation/feedback-layout", "settings.validation/narrow-host",
                 "input.settings/native/empty-favorites", "settings.guide/favorite-page", NativeTopP, "cards.creation-date/run-all",
                 "settings.proxy/retired-proxy-inputs-cannot-block-formal-reading", "popup.direction/run",
                 "popup.search-adjustment/native/drafts-apply-tile-input", "input.clear/run-requests", "input.page-entry/run-all"]),
        _ => null
    };

    private static RegressionDependency StreamingRuntime() =>
        new("streaming-runtime", ["streaming", "playback", "settings.streaming", "repository.architecture", "settings.proxy",
            "settings.guide", "settings.api-key", "lifecycle.activity-dispatcher", "numeric.top-p"],
            ["settings.proxy/retired-proxy-inputs-are-discarded-and-socket-uses-system-proxy",
             "settings.proxy/retired-proxy-inputs-cannot-block-formal-reading", NativeTopP,
             "settings.guide/playback-ownership", "settings.api-key/request-paths-preserve-preflight-and-bearer"]);

    // The runner's timeout guard drives a real player with a fake clock and output.
    private static RegressionDependency PlaybackRuntime()
    {
        var dependency = StreamingRuntime();
        return dependency with { RequiredIds = [.. dependency.RequiredIds, "runner.process/run-all"] };
    }

    // Only the framing controls reach the decoder. The short-prefix guards
    // stop at the test's own length checks and never consume the real files.
    private static RegressionDependency Mp3Runtime()
    {
        var playback = PlaybackRuntime();
        return playback with
        {
            RequiredIds = [.. playback.RequiredIds, "runner.contracts/mp3-header-only", "runner.contracts/mp3-single-frame",
                "runner.contracts/mp3-metadata-tail", "runner.contracts/mp3-whole-and-cut", "runner.contracts/mp3-invalid-header"]
        };
    }

    // Settings initialization uses both caches and creates default VoiceSearchOptions before any request.
    // The host can supply the metadata cache or the view model can create one.
    private static bool IsSharedInput(string path) =>
        path == Product + "Presentation/PreviewRefreshCoordinator.cs" || path == Product + "Presentation/PreviewPlaybackController.cs" ||
        path == Product + "Caching/CoverImageCacheService.cs" || path == Product + "Caching/VoiceMetadataCache.cs" ||
        path == Product + "FishAudio/VoiceSearchCriteria.cs" ||
        path.StartsWith("tests/STranslate.Plugin.Tts.FishAudio.Tests/TestInfrastructure/", StringComparison.Ordinal) ||
        path.StartsWith("tests/STranslate.Plugin.Tts.FishAudio.Tests/Runner/", StringComparison.Ordinal) ||
        path.StartsWith("STranslate.Plugin.Tts.FishAudio/Configuration/", StringComparison.Ordinal) ||
        path.StartsWith("STranslate.Plugin.Tts.FishAudio/Lifecycle/", StringComparison.Ordinal) ||
        path.StartsWith("STranslate.Plugin.Tts.FishAudio/Languages/", StringComparison.Ordinal) ||
        path.EndsWith("SettingsView.xaml", StringComparison.Ordinal) || path.EndsWith("SettingsViewModel.cs", StringComparison.Ordinal) ||
        path.EndsWith(".csproj", StringComparison.Ordinal) || path.StartsWith("tools/FishAudioBuild/", StringComparison.Ordinal) ||
        path.StartsWith(".github/workflows/", StringComparison.Ordinal) ||
        path is "mise.toml" or "global.json" or "Directory.Build.props" or "Directory.Build.targets";
}
