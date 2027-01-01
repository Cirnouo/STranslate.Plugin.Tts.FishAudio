using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using iNKORE.UI.WPF.Modern;
using STranslate.Plugin.Tts.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.View;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using static AccountRequestFixture;
using static ContextProxy;
using static RuntimeOverrideScopes;
using static StaTestHost;
using static TestAssertions;

internal static class FirstRunLayoutSuite
{
    internal static async Task RunAsync()
    {
        foreach (var width in new[] { 320, 600 })
            foreach (var dark in new[] { false, true })
                await RunOnStaThreadAsync(() => NavigateAsync(width, dark));
    }

    internal static Task NarrowHostAsync() => RunOnStaThreadAsync(() =>
    {
        // Match the minimum TTS column and the space reserved for the host scrollbar.
        const int width = 300;
        using var plugin = new Main();
        plugin.Init(CreateContext(settings: new Settings { Guide = GuideStorageSuite.ResumeAt(GuideItem.Generation) }));
        var view = (SettingsView)plugin.GetSettingUI();
        var vm = (SettingsViewModel)view.DataContext;
        var host = new iNKORE.UI.WPF.Modern.Controls.ScrollViewerEx
        {
            Width = width, Height = 460,
            Content = new ContentControl { Content = view, Margin = new Thickness(0, 0, 20, 0) },
        };
        SettingsLayoutSuite.ApplyTheme(host);
        using var source = new HwndSource(new HwndSourceParameters("Narrow TTS settings")
        {
            Width = width, Height = 460, WindowStyle = unchecked((int)0x80000000),
        });
        source.RootVisual = host;
        void Layout() => SettingsLayoutSuite.Layout(host, width);
        void CheckHit(FrameworkElement element)
        {
            var point = element.TranslatePoint(new Point(element.ActualWidth / 2, element.ActualHeight / 2), host);
            var hit = host.InputHitTest(point) as System.Windows.Media.Visual;
            AssertEqual(true, hit == element || hit is not null && element.IsAncestorOf(hit),
                $"The host routes pointer input to {element.GetType().Name} at {point} after scrolling");
        }
        try
        {
            Layout();
            var bubble = (GuideBubble)view.FindName("Guide");
            var skip = (Button)bubble.FindName("SkipGuide");
            AssertEqual(1, vm.GuideStep, "Resume at the last section without a credential");
            CheckHit(skip);
            host.ScrollToEnd();
            Layout();
            var section = (Panel)view.FindName("GenerationSection");
            var last = (iNKORE.UI.WPF.Modern.Controls.SettingsCard)section.Children[^1];
            CheckHit((FrameworkElement)last.Content);
            CheckHit((Button)bubble.FindName("GuideNext"));
            skip.Focus();
            vm.RequestSkipCommand.Execute(null);
            Layout();
            var stay = (Button)bubble.FindName("ContinueGuide");
            AssertEqual(true, stay.IsKeyboardFocused, "Keyboard confirmation defaults to keeping the guide");
            CheckHit(stay);
            vm.CancelSkipCommand.Execute(null);
            Layout();
            AssertEqual(true, skip.IsKeyboardFocused, "Cancel restores the skip action");
            vm.RequestSkipCommand.Execute(null);
            Layout();
            vm.ConfirmSkipCommand.Execute(null);
            Layout();
            AssertEqual(true, vm.IsFullEditor && !bubble.IsVisible && ((FrameworkElement)view.FindName("ApiKeyCard")).IsEnabled,
                "Confirming skip removes the overlay and restores input");
            return Task.CompletedTask;
        }
        finally { source.RootVisual = null; }
    });

    private static async Task NavigateAsync(int width, bool dark)
    {
        using var network = OverrideNetworkAvailability(true);
        var (service, http) = TestHttpServiceProxy.Create();
        var keyResponse = ScopedWithoutBilling;
        http.GetAsyncHandler = (url, _, _) => url switch
        {
            SelfUrl => Task.FromResult(keyResponse),
            WalletUrl => throw new System.Net.Http.HttpRequestException("rejected", null, System.Net.HttpStatusCode.Unauthorized),
            _ => throw new InvalidOperationException("Unexpected guide request"),
        };
        using var plugin = new Main();
        plugin.Init(CreateContext(settings: new Settings(), httpService: service));
        var view = (SettingsView)plugin.GetSettingUI();
        var vm = (SettingsViewModel)view.DataContext;
        var scroll = new ScrollViewer
        {
            Height = 240, Width = width, Content = view, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = dark ? new Thickness(0, 7, 0, 7) : default,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        SettingsLayoutSuite.ApplyTheme(scroll);
        scroll.Resources.MergedDictionaries.OfType<ThemeResources>().Single().RequestedTheme =
            dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        ThemeManager.SetRequestedTheme(scroll, dark ? ElementTheme.Dark : ElementTheme.Light);
        var languages = new[] { "en", "ja", "ko", "ru", "tr", "zh-tw", "zh-cn" }
            .Select(locale => new ResourceDictionary
            {
                Source = new Uri(FindRepoFile($"STranslate.Plugin.Tts.FishAudio/Languages/{locale}.xaml"), UriKind.Absolute),
            }).ToArray();
        var languageIndex = scroll.Resources.MergedDictionaries.Count;
        scroll.Resources.MergedDictionaries.Add(languages[^1]);
        using var source = new HwndSource(new HwndSourceParameters("First setup")
        {
            Width = width, Height = 240, WindowStyle = unchecked((int)0x80000000),
        });
        source.RootVisual = scroll;
        var bubble = (GuideBubble)view.FindName("Guide");
        FrameworkElement Part(string name) => (FrameworkElement)(view.FindName(name) ?? bubble.FindName(name));
        string[] sections = ["Account", "Voice", "Model", "Audio", "Prosody", "Generation", "Misc"];
        string Label(string name) => (string)scroll.FindResource("STranslate_Plugin_Tts_FishAudio_Guide_" + name);
        void InvokeButton(string name)
        {
            var button = (Button)Part(name);
            AssertEqual(true, button.IsVisible && button.IsEnabled, $"{name} must be available for navigation");
            var peer = new ButtonAutomationPeer(button);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
        }
        void Layout()
        {
            SettingsLayoutSuite.Layout(scroll, width);
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            scroll.UpdateLayout();
        }
        Rect Bounds(FrameworkElement element) => new(element.TranslatePoint(default, scroll), element.RenderSize);
        void CheckStep(int step)
        {
            Layout();
            var context = $"step {step}, {width}, {dark}, {Label("VoiceTitle")}";
            AssertEqual(step, vm.GuideStep, context);
            var sectionIndex = step <= 2 ? step - 1 : step - 2;
            AssertEqual($"{step} / 7", ((TextBlock)Part("StepNumber")).Text, context);
            AssertEqual(Label(step == 3 ? "PresetsTitle" : sections[sectionIndex] + "Title"), ((TextBlock)Part("StepTitle")).Text, context);
            AssertEqual(Label(step == 7 ? "Finish" : "Next"), ((TextBlock)((Button)Part("GuideNext")).Content).Text, context);
            for (var i = 0; i < sections.Length; i++)
            {
                var section = Part(sections[i] + "Section");
                AssertEqual(true, section.IsVisible, $"The editor retains {sections[i]} in {context}");
                AssertEqual(sectionIndex == i, section.IsEnabled, $"Only the current section accepts input in {context}");
            }

            var outline = Bounds(Part("GuideOutline"));
            var group = Bounds(Part(sections[sectionIndex] + "Section"));
            var help = Bounds(bubble);
            AssertEqual(true, help.Top >= -1 && help.Bottom <= scroll.ActualHeight + 1 && help.Left >= 0 && help.Right <= width,
                $"The bubble stays in the host viewport in {context}: {help}");
            AssertEqual(true, outline.Height > 14 && outline.Top >= -1 && outline.Bottom <= scroll.ActualHeight + 1
                && group.Top <= outline.Top + 8 && group.Bottom >= outline.Bottom - 8,
                $"The spotlight covers a visible slice of its section in {context}: {outline} / {group}");
            AssertEqual(true, step is 2 or 3 or 7 ? help.Bottom < outline.Top : help.Top > outline.Bottom,
                $"The bubble points at the section without hiding it in {context}");
            var mask = (System.Windows.Shapes.Path)Part("GuideShade");
            var middle = new Point(outline.Left + outline.Width / 2, outline.Top + outline.Height / 2);
            AssertEqual(false, mask.Data.FillContains(scroll.TranslatePoint(middle, mask)), "The highlighted area passes input to real controls");
            AssertEqual(true, mask.Data.FillContains(scroll.TranslatePoint(new Point(1, middle.Y), mask)), "The shade covers the background");
            var instructions = (ScrollViewer)Part("Instructions");
            if (instructions.IsVisible && instructions.ScrollableHeight > 0)
                AssertEqual(true, instructions.Focusable && instructions.IsTabStop, "Keyboard users can scroll long instructions");

            var nav = Bounds(Part("GuideNavigation"));
            var skip = Bounds(Part("SkipGuide"));
            var next = Bounds(Part("GuideNext"));
            var first = step == 1 ? next : Bounds(Part("GuideBack"));
            AssertEqual(step > 1, Part("GuideBack").IsVisible, "The first step has one action");
            AssertEqual(true, first.Top >= skip.Bottom && Math.Abs(next.Right - nav.Right) <= 1 && next.Bottom <= help.Bottom + 1,
                $"Actions align with the inner edge of the bubble in {context}: {nav} / {next}");
            AssertEqual(true, width == 320 ? Math.Abs(first.Left - nav.Left) <= 1 : first.Left > nav.Left + 20,
                $"Narrow actions span the row, wide actions align right in {context}");
            if (step > 1)
                AssertEqual(true, Math.Abs(first.Width - next.Width) <= 1 && Math.Abs(first.Top - next.Top) <= 1
                    && Math.Abs(next.Left - first.Right - 8) <= 1, "Equal button widths with one eight-DIP gap");
            if (step == 2)
            {
                var hints = (WrapPanel)Part("GuideVoiceHint");
                AssertEqual(2, hints.Children.OfType<StackPanel>().Count(), "Each action icon stays in its phrase");
                foreach (var phrase in hints.Children.OfType<StackPanel>())
                    AssertEqual(true, phrase.ActualWidth > 0 && phrase.ActualWidth <= hints.ActualWidth + 1,
                        $"A complete action phrase fits in {context}");
            }
        }
        void CheckLanguages(int step, string? expectedHint = null)
        {
            foreach (var language in languages)
            {
                scroll.Resources.MergedDictionaries[languageIndex] = language;
                CheckStep(step);
                if (expectedHint is not null)
                    AssertEqual(Label(expectedHint), ((TextBlock)Part("GuideAccountHint")).Text,
                        "The account hint follows both grants and language");
            }
        }
        try
        {
            CheckLanguages(1);
            var accountHint = (TextBlock)Part("GuideAccountHint");
            AssertEqual(Label("AccountHint"), accountHint.Text, "Before validation the guide explains setup");
            InvokeButton("SkipGuide");
            Layout();
            AssertEqual(true, Part("SkipConfirmation").IsVisible && !Part("GuideNavigation").IsVisible,
                "Skipping requires confirmation in place of the normal navigation");
            AssertEqual(false, Part("ApiKeyInput").IsEnabled, "The modal also prevents keyboard edits to the active card");
            InvokeButton("ContinueGuide");
            CheckStep(1);
            InvokeButton("Fold");
            CheckStep(1);
            AssertEqual(false, Part("Instructions").IsVisible, "Folding hides only the hints");
            InvokeButton("GuideNext");
            CheckLanguages(2);
            var browseHint = (TextBlock)Part("GuideBrowseHint");
            AssertEqual(Label("VoiceListen"), browseHint.Text, "The default tab explains search and audition");
            vm.EditSearchOptions(["de"], "score");
            Layout();
            AssertEqual(Label("VoiceFilters"), browseHint.Text, "Changed filters explain manual search and clearing results");
            vm.SwitchToByIdCommand.Execute(null);
            Layout();
            AssertEqual(Label("VoiceId"), browseHint.Text, "ID lookup takes precedence over stored filters");
            vm.SwitchToFavoritesCommand.Execute(null);
            Layout();
            AssertEqual(Label("VoiceLikes"), browseHint.Text, "Favorites explain how to remove likes");
            AssertEqual(false, Part("GuideLikeAction").IsVisible, "Already liked voices need no add action");
            vm.SwitchToSearchCommand.Execute(null);
            Layout();
            AssertEqual(Label("VoiceFilters"), browseHint.Text, "Returning to search restores filter guidance");
            AssertEqual(true, Part("GuideLikeAction").IsVisible, "The like action returns on the search tab");
            vm.EditSearchOptions(null, "score");
            Layout();
            AssertEqual(Label("VoiceListen"), browseHint.Text, "Clearing filters restores the initial search hint");
            AssertEqual(true, Part("Instructions").IsVisible, "A new step opens expanded");
            InvokeButton("GuideNext");
            CheckLanguages(3);
            AssertEqual(true, Part("LanguagePresetsHint").IsVisible && !Part("GuideVoiceHint").IsVisible,
                "The language tip has its own localized explanation");
            var choice = (iNKORE.UI.WPF.Modern.Controls.ToggleSwitch)Part("GuideAutoSelectVoiceSwitch");
            var instructions = (TextBlock)Part("LanguagePresetsHint");
            AssertEqual(true, choice.IsOn && Part("VoiceProfilePicker").IsVisible, "New services show the preset entry");
            AssertEqual(Label("PresetsHint"), instructions.Text, "Enabled services see the setup instructions");
            choice.SetCurrentValue(iNKORE.UI.WPF.Modern.Controls.ToggleSwitch.IsOnProperty, false);
            CheckStep(3);
            AssertEqual(false, Part("VoiceProfilePicker").IsVisible, "Opting out hides the entry immediately");
            AssertEqual(Label("PresetsOff"), instructions.Text, "The tip explains how to reveal the menu");
            choice.SetCurrentValue(iNKORE.UI.WPF.Modern.Controls.ToggleSwitch.IsOnProperty, true);
            CheckStep(3);
            AssertEqual(true, Part("VoiceProfilePicker").IsVisible, "Re-enabling reveals the menu in place");
            AssertEqual(Label("PresetsHint"), instructions.Text, "Activation leads to assignment in the same guide item");
            InvokeButton("GuideNext");
            CheckLanguages(4);
            AssertEqual(false, Part("PickedVoice").IsVisible, "The model bubble omits an empty voice");
            AssertEqual(0, http.GetCallCount, "Unconfigured navigation must not fetch credit or voices");
            InvokeButton("GuideBack");
            CheckStep(3);
            InvokeButton("GuideBack");
            CheckStep(2);
            InvokeButton("GuideBack");
            CheckStep(1);
            vm.ApiKey = AppliedKey;
            await vm.ValidateApiKeyCommand.ExecuteAsync(null);
            AssertEqual(true, vm.IsApiKeyVerified, "Guide validation succeeds independently of wallet permissions");
            Layout();
            AssertEqual(Label("AccountNoBilling"), accountHint.Text, "A missing wallet scope does not block speech");
            foreach (var (payload, hint) in new[]
            {
                (TtsOnly, "AccountSpeechOnly"),
                ("""{"key_type":"scoped","effective_scopes":["tts:write","billing:read"]}""", "AccountNoVoice"),
                (BillingWithoutTts, "AccountNoSpeech"),
                ("""{"key_type":"scoped","effective_scopes":[]}""", "AccountNoSpeech"),
            })
            {
                keyResponse = payload;
                await vm.ValidateApiKeyCommand.ExecuteAsync(null);
                if (hint == "AccountNoSpeech")
                {
                    CheckStep(1);
                    AssertEqual(Label(hint), accountHint.Text, "Speech denial takes precedence over optional grants");
                }
                else CheckLanguages(1, hint);
            }
            keyResponse = ScopedWithBilling;
            await vm.ValidateApiKeyCommand.ExecuteAsync(null);
            Layout();
            AssertEqual(Label("AccountReady"), accountHint.Text, "A verified key can refresh credit separately");
            AssertEnumerableEqual(Enumerable.Repeat(SelfUrl, 6), http.GetUrls, "The account guide checks only the key on each click");
            await vm.RefreshCreditCommand.ExecuteAsync(null);
            Layout();
            AssertEqual(Label("AccountRetry"), accountHint.Text, "Wallet authentication failure hides the refresh suggestion");
            await vm.ValidateApiKeyCommand.ExecuteAsync(null);
            Layout();
            AssertEqual(Label("AccountReady"), accountHint.Text, "Revalidation restores the balance action");
            AssertEnumerableEqual(Enumerable.Repeat(SelfUrl, 6).Append(WalletUrl).Append(SelfUrl), http.GetUrls,
                "Only the explicit refresh requests the wallet");
            vm.GuideNextCommand.Execute(null);
            CheckStep(2);
            var voice = new VoiceSearchItem { Id = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", Title = "Voice" };
            vm.SearchResults = [voice];
            vm.HasSearched = true;
            Layout();
            var startOffset = scroll.VerticalOffset;
            scroll.ScrollToEnd();
            CheckStep(2);
            AssertEqual(true, scroll.VerticalOffset > startOffset, "Long results scroll in the host");
            vm.SelectVoiceCommand.Execute(voice);
            CheckStep(2);
            AssertEqual(true, Bounds(Part("VoiceSection")).Top >= Bounds(bubble).Bottom, "Applying a voice reveals the start of the group");
            InvokeButton("GuideNext");
            CheckStep(3);
            InvokeButton("GuideNext");
            CheckStep(4);
            AssertEqual(voice.Title, ((TextBlock)Part("SelectedTitleText")).Text, "The editor retains the applied voice");
            AssertEqual(Label("Change"), ((Button)Part("GuideVoiceAction")).Content, "The bubble can return to voice selection");
            vm.SelectedModel = FishAudioModelPolicy.S3ProModel;
            Layout();
            AssertEqual(false, string.IsNullOrWhiteSpace(((TextBlock)Part("PricingNotice")).Text),
                "The model step explains the cost of synthesis");
            InvokeButton("GuideVoiceAction");
            CheckStep(2);
            vm.ClearVoiceCommand.Execute(null);
            InvokeButton("GuideNext");
            CheckStep(3);
            InvokeButton("GuideNext");
            CheckStep(4);
            AssertEqual(false, Part("GuideVoiceAction").IsVisible, "Removing a voice also removes the change action");
            InvokeButton("GuideNext");
            CheckLanguages(5);
            AssertEqual(Label("Mp3Hint"), ((TextBlock)Part("AudioHint")).Text, "The default format has an MP3 hint");
            vm.AudioFormat = "pcm";
            Layout();
            AssertEqual(Label("PcmHint"), ((TextBlock)Part("AudioHint")).Text, "Selecting PCM shows the uncompressed format hint");
            vm.AudioFormat = "mp3";
            CheckStep(5);
            AssertEqual(Label("Mp3Hint"), ((TextBlock)Part("AudioHint")).Text, "Changing format explains the bitrate");
            AssertEqual(true, Part("Mp3BitrateSelector").IsVisible, "The real bitrate control expands inside the spotlight");
            vm.AudioFormat = "opus";
            CheckLanguages(5);
            AssertEqual(Label("OpusHint"), ((TextBlock)Part("AudioHint")).Text, "Opus has its own live guide hint");
            AssertEqual(true, Part("OpusBitrateSelector").IsVisible && !Part("Mp3BitrateSelector").IsVisible,
                "Only the active bitrate selector can receive input in the guide");
            vm.AudioFormat = "pcm";
            InvokeButton("GuideNext");
            CheckLanguages(6);
            vm.SelectedAvailableModel = FishAudioModelPolicy.Drama3Model;
            Layout();
            AssertEqual(Visibility.Collapsed, Part("LoudnessHint").Visibility, "Drama-3 leaves no empty loudness row");
            vm.SelectedAvailableModel = FishAudioModelPolicy.S3ProModel;
            Layout();
            AssertEqual(true, Part("LoudnessHint").IsVisible, "The loudness row returns with a supported model");
            AssertEqual(Label("LoudnessHint"), ((TextBlock)Part("LoudnessHint")).Text, "S3 Pro offers loudness normalization");
            InvokeButton("GuideNext");
            CheckLanguages(7);
            AssertEqual(Label("AutoSamplingHint"), ((System.Windows.Documents.Run)bubble.FindName("SamplingHint")).Text,
                "S3 explains automatic sampling");
            scroll.Height = 604;
            CheckStep(7);
            scroll.Content = null;
            Layout();
            scroll.Content = view;
            CheckStep(7);
            scroll.ScrollToEnd();
            CheckStep(7);
            AssertEqual(true, Bounds(Part("GenerationSection")).Bottom <= scroll.ActualHeight, "Even the last control can be reached");
            for (var step = 6; step >= 4; --step)
            {
                InvokeButton("GuideBack");
                CheckStep(step);
            }
            vm.SelectedAvailableModel = FishAudioModelPolicy.S2ProModel;
            for (var step = 5; step <= 7; ++step)
            {
                InvokeButton("GuideNext");
                CheckStep(step);
                if (step == 6)
                    AssertEqual(Label("LoudnessHint"), ((TextBlock)Part("LoudnessHint")).Text,
                        "S2 explains loudness normalization");
            }
            AssertEqual(Label("SamplingHint"), ((System.Windows.Documents.Run)bubble.FindName("SamplingHint")).Text,
                "S2 explains editable sampling");
            InvokeButton("GuideNext");
            Layout();
            AssertEqual(Visibility.Collapsed, Part("GuideLayer").Visibility, "Completion closes the guide");
            AssertEqual(true, sections.All(key => Part(key + "Section").IsEnabled), "Completion re-enables all editor groups");
            AssertEqual((string)languages[^1]["STranslate_Plugin_Tts_FishAudio_RandomVoice"],
                ((TextBlock)Part("SelectedTitleText")).Text, "The full editor retains the random voice label");
            if (width == 320 && !dark)
            {
                vm.AudioFormat = "mp3";
                Layout();
                var bitrate = (ComboBox)Part("Mp3BitrateSelector");
                bitrate.BringIntoView();
                Layout();
                bitrate.IsDropDownOpen = true;
                try
                {
                    Layout();
                    var item = (ComboBoxItem)bitrate.ItemContainerGenerator.ContainerFromIndex(0);
                    AssertNotNull(item, "The previously hidden bitrate selector has a generated dropdown");
                    ControlCursorSuite.AssertHand(item, "Late dropdowns retain the scoped action cursor after setup");
                }
                finally { bitrate.IsDropDownOpen = false; }
            }
        }
        finally { source.RootVisual = null; }
    }
}
