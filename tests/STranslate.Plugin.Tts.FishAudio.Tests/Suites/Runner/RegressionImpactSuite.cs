using static TestAssertions;

internal static class RegressionImpactSuite
{
    private const string Product = "STranslate.Plugin.Tts.FishAudio/";
    private const string Suites = "tests/STranslate.Plugin.Tts.FishAudio.Tests/Suites/";
    private const string Reinitialize = "lifecycle.initialization/reinitialized-settings-view-uses-new-context-and-settings";
    private const string Storage = "settings.storage/production-uses-settings-store-for-context-storage";
    private const string Preview = Product + "Presentation/PreviewAudioDownloader.cs";
    private const string Socket = Product + "Streaming/FishAudioSocket.cs";
    private const string ProxyCase = "settings.proxy/retired-proxy-inputs-are-discarded-and-socket-uses-system-proxy";
    private const string GuideCase = "settings.guide/pending-preview";
    private const string TopPCase = "numeric.top-p/raw-settings-cannot-send-zero-through-http-or-native-payloads";

    private static void OfflineStartupRequiresModelLayout(IReadOnlyList<RegressionCase> registry)
    {
        const string policy = Product + "FishAudio/FishAudioRequestPolicy.cs";
        const string controls = "settings.layout/s3-model-controls-follow-capabilities";
        const string latency = "settings.layout/s3-free-latency-remains-visible-after-model-switch";
        var head = new string('a', 40);
        var changes = new RegressionChanges(head, [new(policy, 'M', "100644", "100644")]);
        var selected = RegressionImpact.SelectPushChanges(registry, changes);
        AssertEqual(true, !selected.ConservativeFallback && selected.Ids.Contains(controls) && selected.Ids.Contains(latency),
            "Both offline S3 layout hosts run startup preflight even without a credit request");
        foreach (var id in new[] { controls, latency })
            AssertEqual(true, RegressionImpact.SelectPushChanges(registry.Where(item => item.Id != id).ToArray(), changes).ConservativeFallback,
                "Another account or layout case cannot replace a missing preflight caller");

        var previous = new RegressionSourceIdentity
        {
            Available = true, Dirty = true, Commit = head, DirtyScopeRecorded = true,
            DirtyRuleIds = ["impact-v13", "voice-provider-cache"],
            DirtyAffectedIds = selected.Ids.Except([controls, latency]).ToArray()
        };
        AssertEqual(true, RegressionImpact.Recover(registry, previous, new(head, [])).ConservativeFallback,
            "A reverted request policy edit cannot reuse a dirty scope that omitted the two startup paths");
    }

    private static void GitChangesPreserveBothSides()
    {
        var id = new string('a', 40);
        var zero = new string('0', 40);
        var changed = RegressionChange.Parse(System.Text.Encoding.UTF8.GetBytes(
            $":100644 100644 {id} {zero} M\0docs/a\n中文.md\0:100644 000000 {id} {zero} D\0old.md\0" +
            $":000000 100644 {zero} {id} A\0new.md\0:100644 100755 {id} {id} M\0mode.md\0"), "extra.md\0"u8.ToArray());
        AssertEqual(true, changed is [{ IsRegularEdit: true, Path: "docs/a\n中文.md" }, { Status: 'D', IsRegularEdit: false },
            { Status: 'A', IsRegularEdit: false }, { IsRegularEdit: false }, { Status: '?', IsRegularEdit: false }],
            "Raw Git paths retain newlines, non-ASCII text, both sides of a rename, mode changes and untracked inputs");
        AssertEqual(true, RegressionChange.Parse([], []) is [] && RegressionChange.Parse("truncated"u8.ToArray(), []) is null &&
            RegressionChange.Parse([], [255, 0]) is null && RegressionChange.Parse([], "a\0a\0"u8.ToArray()) is null,
            "Malformed evidence is distinct from an unchanged tree");
        static byte[] Record(string oldId, string mode = "100644") => System.Text.Encoding.UTF8.GetBytes(
            $":{mode} 100644 {oldId} {new string('0', oldId.Length)} M\0docs/glossary.md\0");
        AssertEqual(true, RegressionChange.Parse(Record(new string('b', 64)), []) is [{ IsRegularEdit: true }] &&
            RegressionChange.Parse(Record(zero), []) is null && RegressionChange.Parse(Record(id, "123456"), []) is null &&
            RegressionChange.Parse(Record(id), "docs/glossary.md\0"u8.ToArray()) is null,
            "An edit needs a real old object, valid modes and a unique path, including in SHA-256 repositories");
    }

    internal static void Verify()
    {
        GitChangesPreserveBothSides();
        var registry = RegressionCatalog.Create();
        var preview = Select(Preview, "preview", "cards.avatar", "voice.favorites", "voice.credentials", "voice.credential-display", "voice.selection",
            "voice.language", "lifecycle.activity-dispatcher", "repository.architecture", "settings.guide");
        AssertEqual(true, preview.RuleIds.SequenceEqual(["preview-ownership"]) &&
            preview.RecommendedGroups.Contains("cards.avatar") && preview.Ids.Contains(GuideCase) && preview.Ids.Contains("voice.selection/profile-preview") &&
            preview.Ids.Contains("voice.language/run-all"), "Preview retains the guide cancellation and language consumers");
        foreach (var file in new[] { "PreviewRefreshCoordinator.cs", "PreviewPlaybackController.cs" })
        {
            var path = Product + "Presentation/" + file;
            var change = new RegressionChange(path, 'M', "100644", "100644");
            var branch = new RegressionChanges(new string('a', 40), [change]);
            var docs = new RegressionChanges(new string('b', 40), [change with { Path = "docs/glossary.md" }]);
            foreach (var impact in new[] { RegressionImpact.Select(registry, [path]), RegressionImpact.SelectChanges(registry, branch),
                RegressionImpact.SelectPushChanges(registry, docs.WithPrevious(branch)) })
                AssertEqual(true, impact.ConservativeFallback && impact.RuleIds.Contains("shared-input") &&
                    impact.Ids.SetEquals(registry.Select(item => item.Id)) && impact.Ids.Contains("input.clear/run-requests") &&
                    impact.Ids.Contains("input.settings/native/copy/en/width-400/search"),
                    "Shared preview ownership includes input edits and view-model cleanup outside preview groups");
        }
        var player = RegressionImpact.Select(registry, [Product + "Presentation/NAudioPreviewAudioPlayer.cs"]);
        AssertEqual(true, !player.ConservativeFallback && player.Ids.SetEquals(preview.Ids),
            "The native player is created on playback and keeps the downloader scope");
        const string urlPolicy = Product + "Presentation/PreviewAudioUrlPolicy.cs";
        const string snapshot = "voice.favorite-cache/favorite-snapshots-persist-only-public-display-metadata";
        var url = RegressionImpact.Select(registry, [urlPolicy]);
        AssertEqual(true, !url.ConservativeFallback && url.Ids.Contains(snapshot) &&
            url.Ids.SetEquals(preview.Ids.Union(registry.Where(item => item.Id.StartsWith("voice.favorite-cache/", StringComparison.Ordinal))
                .Select(item => item.Id))), "URL validation also governs public favorite display snapshots");
        AssertEqual(true, RegressionImpact.Select(registry.Where(item => item.Id != snapshot).ToArray(), [urlPolicy]).ConservativeFallback,
            "Other cache tests cannot replace the public snapshot contract");
        var socket = Select(Socket, "streaming", "playback", "settings.streaming", "repository.architecture", "settings.proxy",
            "numeric.top-p", "settings.api-key", "settings.guide", "lifecycle.activity-dispatcher");
        AssertEqual(true, socket.Ids.Contains(ProxyCase), "The socket depends on the system proxy contract in Settings");
        const string process = "runner.process/run-all";
        string[] framing = ["runner.contracts/mp3-header-only", "runner.contracts/mp3-single-frame",
            "runner.contracts/mp3-metadata-tail", "runner.contracts/mp3-whole-and-cut", "runner.contracts/mp3-invalid-header"];
        foreach (var leaf in new[] { "Playback/IncrementalMp3Decoder.cs", "Playback/StreamingAudioContracts.cs" })
        {
            var decoder = RegressionImpact.Select(registry, [Product + leaf]);
            AssertEqual(true, !decoder.ConservativeFallback && decoder.Ids.SetEquals(socket.Ids.Append(process).Concat(framing)),
                "Only framing controls that call the MP3 decoder add coverage over the playback baseline");
            foreach (var required in framing)
                AssertEqual(true, RegressionImpact.Select(registry.Where(item => item.Id != required).ToArray(),
                    [Product + leaf]).ConservativeFallback, "A missing decoder control prevents narrowing");
        }
        foreach (var leaf in new[] { "Playback/StreamingAudioPlayer.cs", "Playback/StreamingPcmBuffer.cs",
            "Streaming/StreamingActivity.cs", "Streaming/StreamingContracts.cs" })
        {
            var playback = RegressionImpact.Select(registry, [Product + leaf]);
            AssertEqual(true, !playback.ConservativeFallback && playback.Ids.SetEquals(socket.Ids.Append(process)),
                "The process guard exercises the playback stall baseline and single-stop cleanup");
            AssertEqual(true, RegressionImpact.Select(registry.Where(item => item.Id != process).ToArray(),
                [Product + leaf, Socket]).ConservativeFallback, "Streaming cases cannot mask a missing playback guard");
        }
        foreach (var file in new[] { "SynthesisRequest.cs", "FishAudioStreamingProtocol.cs" })
        {
            var request = RegressionImpact.Select(registry, [Product + "Streaming/" + file]);
            AssertEqual(true, !request.ConservativeFallback && request.Ids.Contains(TopPCase) &&
                request.Ids.Contains("settings.guide/playback-ownership") &&
                request.Ids.Contains("settings.api-key/request-paths-preserve-preflight-and-bearer"),
                "Native request changes retain payload, guide and API preflight assertions");
        }

        foreach (var file in new[] { "Caching/CoverImageCacheService.cs", "Caching/VoiceMetadataCache.cs",
            "FishAudio/VoiceSearchCriteria.cs" })
        {
            var change = new RegressionChange(Product + file, 'M', "100644", "100644");
            var affected = RegressionImpact.SelectChanges(registry, new(new string('a', 40), [change]));
            AssertEqual(true, affected.ConservativeFallback && affected.RuleIds.Contains("shared-input") &&
                affected.Ids.SetEquals(registry.Select(item => item.Id)),
                "The view model initializes both caches and default search options without a request");
        }

        var provider = RegressionImpact.Select(registry, [Product + "FishAudio/FishAudioApi.cs"]);
        AssertEqual(true, !provider.ConservativeFallback && provider.Ids.Contains("settings.credit/manual-credit-refresh-shows-balance-and-success") &&
            provider.Ids.Contains(TopPCase) && provider.Ids.Contains("settings.guide/favorite-page") &&
            provider.Ids.Contains("input.settings/native/empty-favorites") && provider.Ids.Contains("input.clear/run-requests") &&
            provider.Ids.Contains("input.page-entry/run-all") && provider.Ids.Contains("popup.search-adjustment/native/drafts-apply-tile-input"),
            "Provider changes retain credit, search requests, pagination and favorites");
        const string restoredCover = "settings.streaming/view-model-format-and-model-toggles-preserve-settings";
        AssertEqual(true, provider.Ids.Contains(restoredCover) &&
            registry.Where(item => item.Partition != "core").All(item => provider.Ids.Contains(item.Id)),
            "Cover URL construction reaches populated settings and card hosts even when no HTTP request runs");
        AssertEqual(true, RegressionImpact.Select(registry.Where(item => item.Id != restoredCover).ToArray(),
            [Product + "FishAudio/FishAudioApi.cs"]).ConservativeFallback,
            "Other cover consumers cannot mask the restored settings case");
        OfflineStartupRequiresModelLayout(registry);
        foreach (var file in new[] { "FishAudioApi.cs", "Models/WalletCreditResponse.cs", "FishAudioRequestPolicy.cs" })
        {
            var path = Product + "FishAudio/" + file;
            var credit = RegressionImpact.Select(registry, [path]);
            foreach (var id in new[] { "settings.validation/feedback-layout", "settings.validation/narrow-host" })
            {
                AssertEqual(true, !credit.ConservativeFallback && credit.Ids.Contains(id),
                    "Account feedback exercises real credit parsing and request policy with a fake service");
                AssertEqual(true, RegressionImpact.Select(registry.Where(item => item.Id != id).ToArray(),
                    [path]).ConservativeFallback, "Other credit cases cannot replace either account host");
            }
        }
        foreach (var (file, consumer) in new[]
        {
            ("Models/ModelEntity.cs", "cards.creation-date/run-all"),
            ("FishAudioRequestPolicy.cs", "settings.proxy/retired-proxy-inputs-cannot-block-formal-reading")
        })
        {
            var scope = RegressionImpact.Select(registry, [Product + "FishAudio/" + file]);
            AssertEqual(true, !scope.ConservativeFallback && scope.Ids.Contains(consumer),
                "Model and request policy changes reach their cross-suite consumers");
        }
        Select(Product + "Presentation/Converters/AvatarPreviewGlyphSizeConverter.cs", "cards.avatar", "preview",
            "repository.presentation", "settings.alignment", "cards.ink");
        Select(Product + "Presentation/View/PopupViewport.cs", "popup", "input.cursor", "voice.search-adjustment", "repository.presentation");
        Select(Product + "Presentation/View/NumericSlider.cs", "numeric", "input.settings", "input.cursor", "settings.storage",
            "settings.layout", "settings.binding", "settings.alignment", "repository.presentation");
        foreach (var leaf in new[] { "VoiceHeaderPanel.cs", "VoiceDescriptionLine.cs" })
            Select(Product + "Presentation/View/" + leaf, "cards.layout", "cards.description", "cards.like", "cards.avatar",
                "input.settings/native/copy", "input.cursor", "repository.presentation");

        foreach (var file in new[] { "SearchAdjustmentControl.xaml", "SearchAdjustmentControl.xaml.cs", "NumericSlider.cs",
            "VoiceLanguageTags.xaml", "VoiceLanguageTags.xaml.cs", "VoiceHeaderPanel.cs", "VoiceDescriptionLine.cs" })
        {
            var control = Product + "Presentation/View/" + file;
            var edit = new RegressionChange(control, 'M', "100644", "100644");
            var branch = new RegressionChanges(new string('a', 40), [edit with { Path = "docs/glossary.md" }]);
            var combined = branch.WithPrevious(new(new string('b', 40), [edit]));
            var view = RegressionImpact.SelectPushChanges(registry, combined);
            AssertEqual(true, !view.ConservativeFallback && view.RuleIds.Contains("compiled-settings-view") &&
                registry.Where(item => item.Partition != "core").All(item => view.Ids.Contains(item.Id)) && view.Ids.Contains(Reinitialize) &&
                view.Ids.Contains(Storage) == control.EndsWith(".cs", StringComparison.Ordinal),
                "A reverted control edit retains compiled view consumers and applicable source readers");
            foreach (var id in new[] { "settings.cards/release-unhosted-view", "settings.cards/release-hosted-view", Reinitialize })
                AssertEqual(true, RegressionImpact.Select(registry.Where(item => item.Id != id).ToArray(),
                    [control]).ConservativeFallback, "Other view tests cannot replace lifetime or rebinding contracts");
        }
        var withoutInput = registry.Where(item => item.Partition != "native-input").ToArray();
        var incompleteView = RegressionImpact.Select(withoutInput, [Product + "Presentation/View/NumericSlider.cs"]);
        AssertEqual(true, incompleteView.ConservativeFallback && incompleteView.RuleIds.Contains("unmatched-view-partition"),
            "Every native owner is required before a view edit can be narrowed");

        var keyboard = RegressionImpact.Select(registry, [Suites + "Popups/NativeKeyboardStateSuite.cs"]);
        AssertEqual(true, !keyboard.ConservativeFallback && keyboard.Ids.Contains("popup.keyboard-state/run") &&
            keyboard.Ids.Contains("repository.ci/managed-entrypoints") && keyboard.Ids.Contains("runner.contracts/catalog"),
            "Test source selection includes tooling and catalog readers");
        var mixed = RegressionImpact.Select(registry, [Socket, Preview.Replace('/', '\\'), Socket]);
        AssertEqual(true, mixed.Ids.SetEquals(socket.Ids.Union(preview.Ids)), "Inputs combine without duplicates or lost obligations");
        foreach (var path in new[] { Product + "Streaming/Directory.Build.props", Product + "Streaming/Unknown.cs",
            Product + "Presentation/View/SettingsView.xaml", Product + "Presentation/Nested/PreviewAudioDownloader.cs",
            Suites + "Popups/SearchAdjustmentControlSuite.cs", Suites + "Cards/AvatarPreviewSuite.cs" })
        {
            var full = RegressionImpact.Select(registry, [Preview, path]);
            AssertEqual(true, full.ConservativeFallback && full.Ids.Count == registry.Count,
                "Unknown, shared and same-named leaves cannot inherit a selective match");
        }

        foreach (var missing in new[] { ProxyCase, GuideCase, Storage, TopPCase })
        {
            var incomplete = registry.Where(item => item.Id != missing).ToArray();
            var full = RegressionImpact.Select(incomplete, [Preview, Socket]);
            AssertEqual(true, full.ConservativeFallback && full.Ids.Count == incomplete.Length,
                "Other matched groups cannot mask a missing required ID");
        }
        var withoutCursor = registry.Where(item => !item.Id.StartsWith("input.cursor/", StringComparison.Ordinal)).ToArray();
        AssertEqual(true, RegressionImpact.Select(withoutCursor, [Preview, Product + "Presentation/View/PopupViewport.cs"]).ConservativeFallback,
            "Other matched groups cannot mask a missing dependency group");

        RegressionImpactSelection Select(string path, params string[] expectedGroups)
        {
            var result = RegressionImpact.Select(registry, [path]);
            var view = path.StartsWith(Product + "Presentation/View/", StringComparison.Ordinal) ||
                path.StartsWith(Product + "Presentation/Converters/", StringComparison.Ordinal);
            var expected = registry.Where(item => (view && (item.Partition != "core" || item.Id == Reinitialize)) ||
                expectedGroups.Any(group => RegressionSelection.MatchesGroup(item.Id, group)))
                .Select(item => item.Id).Append(Storage);
            AssertEqual(true, !result.ConservativeFallback && result.Ids.SetEquals(expected),
                "Product rules retain expected groups, compiled view owners where applicable and the storage reader");
            return result;
        }
    }
}
