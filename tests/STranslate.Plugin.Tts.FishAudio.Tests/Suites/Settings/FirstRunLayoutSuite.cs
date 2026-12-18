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

    private static async Task NavigateAsync(int width, bool dark)
    {
        using var network = OverrideNetworkAvailability(true);
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetResponseJson = "{\"credit\":\"0\"}";
        using var plugin = new Main();
        plugin.Init(CreateContext(settings: new Settings(), httpService: service));
        var view = (SettingsView)plugin.GetSettingUI();
        var vm = (SettingsViewModel)view.DataContext;
        var scroll = new ScrollViewer
        {
            Height = 240, Width = width, Content = view, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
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
        FrameworkElement Part(string name) => (FrameworkElement)view.FindName(name);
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
        void CheckTop(int step)
        {
            Layout();
            var nav = Part("GuideNavigation");
            var y = nav.TranslatePoint(new Point(), scroll).Y;
            AssertEqual(step, vm.GuideStep, "The host view uses the expected step");
            AssertEqual(true, y >= -1 && y + nav.ActualHeight <= scroll.ActualHeight + 1, "The entire navigation must return to view");
            AssertEqual(Visibility.Collapsed, Part("FullSettings").Visibility, "Hide advanced settings throughout setup");
            AssertEqual(step == 1, Part("AccountSection").IsVisible, "Only the first step shows the account cards");
            AssertEqual(step == 2, Part("SearchTabButton").IsVisible, "Only the second step shows the voice browser");
            AssertEqual(step != 1, Part("SelectedVoiceCard").IsVisible, "Both voice and model steps show the selected voice");
            AssertEqual(step == 3, Part("SynthesisModelCard").IsVisible, "Only the last step shows the model card");
            AssertEqual(step == 3, Part("GuideVoiceAction").IsVisible, "Only the model step links to the voice browser");
            CheckButtonBounds(view, step, width == 320);
        }
        void CheckLanguages(int step)
        {
            foreach (var language in languages)
            {
                scroll.Resources.MergedDictionaries[languageIndex] = language;
                CheckTop(step);
                string Label(string name) => (string)language["STranslate_Plugin_Tts_FishAudio_Guide_" + name];
                var steps = (StackPanel)Part("GuideSteps");
                var indicator = steps.Children.OfType<TextBlock>().Single(text => text.IsVisible);
                AssertEqual(Label($"Step{step}"), indicator.Text, "The step indicator must follow the active locale");
                AssertEqual(Label(step == 3 ? "Finish" : "Next"), ((TextBlock)((Button)Part("GuideNext")).Content).Text,
                    "The primary action must follow the current step and locale");
                if (step == 3)
                {
                    AssertEqual(Label("NoVoice"), ((TextBlock)Part("SelectedTitleText")).Text, "An empty guide selection must be explicit");
                    AssertEqual(Label("SelectVoice"), ((TextBlock)((Button)Part("GuideVoiceAction")).Content).Text,
                        "An empty model step offers voice selection");
                }
            }
        }
        try
        {
            CheckLanguages(1);
            vm.RequestSkipCommand.Execute(null);
            Layout();
            AssertEqual(Visibility.Visible, Part("SkipConfirmation").Visibility, "Skipping requires confirmation");
            vm.CancelSkipCommand.Execute(null);
            Layout();
            InvokeButton("GuideNext");
            CheckLanguages(2);
            InvokeButton("GuideNext");
            CheckLanguages(3);
            AssertEqual(0, http.GetCallCount, "Unconfigured navigation must not fetch credit or voices");
            InvokeButton("GuideVoiceAction");
            CheckTop(2);
            InvokeButton("GuideBack");
            CheckTop(1);
            vm.ApiKey = AppliedKey;
            await vm.RefreshCreditCommand.ExecuteAsync(null);
            vm.GuideNextCommand.Execute(null);
            CheckTop(2);
            var hints = (WrapPanel)Part("GuideVoiceHint");
            AssertEqual(2, hints.Children.OfType<StackPanel>().Count(), "Each action icon stays in its phrase");
            foreach (var phrase in hints.Children.OfType<StackPanel>())
                AssertEqual(true, phrase.ActualWidth > 0 && phrase.ActualWidth <= hints.ActualWidth, "A complete phrase fits the viewport");
            var voice = new VoiceSearchItem { Id = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", Title = "Voice" };
            vm.SearchResults = [voice];
            vm.HasSearched = true;
            Layout();
            scroll.ScrollToEnd();
            Layout();
            AssertEqual(true, scroll.VerticalOffset > 0, "The fixture scrolls the host, not an inner plugin viewport");
            vm.SelectVoiceCommand.Execute(voice);
            CheckTop(2);
            vm.GuideNextCommand.Execute(null);
            CheckTop(3);
            AssertEqual(voice.Title, ((TextBlock)Part("SelectedTitleText")).Text, "The model step retains the applied voice");
            AssertEqual((string)languages[^1]["STranslate_Plugin_Tts_FishAudio_Guide_Change"],
                ((TextBlock)((Button)Part("GuideVoiceAction")).Content).Text, "The applied voice can be changed");
            vm.SelectedModel = FishAudioModelPolicy.S3ProModel;
            Layout();
            AssertEqual(true, ((TextBlock)Part("FreeModelNotice")).Text.Contains("2026", StringComparison.Ordinal),
                "The promotion date remains present for a paid model");
            scroll.ScrollToEnd();
            Layout();
            InvokeButton("GuideVoiceAction");
            CheckTop(2);
            vm.GuideNextCommand.Execute(null);
            CheckTop(3);
            vm.ClearVoiceCommand.Execute(null);
            CheckTop(3);
            AssertEqual((string)languages[^1]["STranslate_Plugin_Tts_FishAudio_Guide_NoVoice"],
                ((TextBlock)Part("SelectedTitleText")).Text, "Clearing the selected voice restores the guide prompt");
            InvokeButton("GuideNext");
            Layout();
            AssertEqual(Visibility.Collapsed, Part("GuideHeader").Visibility, "Completion closes the guide");
            AssertEqual(Visibility.Visible, Part("FullSettings").Visibility, "Completion opens the formal editor");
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

    private static void CheckButtonBounds(SettingsView view, int step, bool narrow)
    {
        var nav = (Grid)view.FindName("GuideNavigation");
        Rect Bounds(string name)
        {
            var element = (FrameworkElement)view.FindName(name);
            return new Rect(element.TranslatePoint(new Point(), nav), element.RenderSize);
        }

        var card = Bounds(step == 1 ? "AccountInfoCard" : "SelectedVoiceCard");
        var skip = Bounds("SkipGuide");
        var next = Bounds("GuideNext");
        var first = step == 1 ? next : Bounds("GuideBack");
        AssertEqual(step > 1, ((Button)view.FindName("GuideBack")).IsVisible, "The first step has a single primary action");
        AssertEqual(true, Math.Abs(next.Right - card.Right) <= 1, "The primary action aligns with the card's right edge");
        if (step > 1)
        {
            AssertEqual(true, Math.Abs(first.Width - next.Width) <= 1, "Back and the primary action have equal widths");
            AssertEqual(true, Math.Abs(first.Top - next.Top) <= 1 && Math.Abs(next.Left - first.Right - 8) <= 1,
                "Both actions share a row with an eight-DIP gap");
        }
        if (narrow)
        {
            AssertEqual(true, first.Top >= skip.Bottom && Math.Abs(first.Left - card.Left) <= 1,
                "Narrow actions span the full card width in a second row");
        }
        else
        {
            AssertEqual(true, skip.Right <= first.Left + 1 && first.Top < skip.Bottom && skip.Top < first.Bottom,
                "Wide navigation keeps Skip and the actions side by side");
        }
    }
}
