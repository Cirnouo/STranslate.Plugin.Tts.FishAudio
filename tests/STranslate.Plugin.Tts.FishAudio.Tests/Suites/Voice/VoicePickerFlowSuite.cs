using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.View;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using static ContextProxy;
using static FavoriteVoicesSuite;
using static StaTestHost;
using static TestAssertions;

internal static class VoicePickerFlowSuite
{
    internal static Task FilterAndRollbackAsync() => RunOnStaThreadAsync(() =>
    {
        var settings = SelectedSettings();
        settings.LanguageVoices["en"] = new VoiceProfile();
        var snackbar = new TestSnackbar();
        var (service, http) = TestHttpServiceProxy.Create();
        var context = CreateContext(settings: settings, snackbar: snackbar, httpService: service);
        var host = (ContextProxy)(object)context;
        using var vm = new SettingsViewModel(context, settings);
        using var surface = new PickerSurface(vm);
        var picker = surface.Picker;
        var start = host.SaveCount;
        Click(picker.ProfileTrigger);
        Click(picker.AddLanguageButton);
        var search = picker.LanguageSearch;
        search.Text = "  ENG  ";
        Drain();
        AssertEqual(0, picker.AvailableRows.Items.Count, "An assigned exact ISO code cannot fall through to partial matches");
        AssertEqual(picker.FindResource("STranslate_Plugin_Tts_FishAudio_Profile_AlreadyAdded"), picker.LanguageStatus.Text,
            "Duplicate and unmatched queries have distinct guidance");
        search.Text = "not-a-language-code";
        Drain();
        AssertEqual(picker.FindResource("STranslate_Plugin_Tts_FishAudio_Profile_NoMatch"), picker.LanguageStatus.Text,
            "A query with no result gets a local message");
        Press(search, Key.Down);
        Press(search, Key.Enter);
        AssertEqual(start, host.SaveCount, "Navigating an empty list never creates a profile");
        search.Text = " " + CultureInfo.GetCultureInfo("ja").NativeName + " ";
        Drain();
        AssertEqual(1, picker.AvailableRows.Items.Count, "The native language name matches under the English UI");
        var create = surface.Row("CreateProfileButton", "ja");
        Press(search, Key.Down);
        AssertEqual(true, surface.FocusRequested(create), "Down moves from the search field to the filtered row");
        host.OnSave = () => throw new IOException("Simulated profile write refusal");
        Click(create);
        AssertEqual(true, picker.ProfilePopup.IsOpen && search.IsVisible && !settings.LanguageVoices.ContainsKey("ja"),
            "A refused addition leaves the filtered list available for retry");
        AssertEqual(("", Id(99)), (vm.VoiceProfileLanguage, vm.VoiceId), "Rejected additions keep the edited default");
        AssertEqual(1, snackbar.ErrorCount, "One refused add has one notification");
        host.OnSave = null;
        Click(surface.Row("CreateProfileButton", "ja"));
        AssertEqual("ja", vm.VoiceProfileLanguage, "A retry selects the newly committed preset");
        AssertEqual(true, picker.ProfilePopup.IsOpen && !search.IsVisible && search.Text.Length == 0,
            "Successful creation returns to the same popup and clears the query");
        AssertEqual(true, surface.FocusRequested(surface.Row("SelectProfileButton", "ja")), "The new row is the WPF focus target");

        host.OnSave = () => throw new IOException("Simulated removal refusal");
        Click(surface.Row("RemoveProfileButton", "ja"));
        AssertEqual(true, settings.LanguageVoices.ContainsKey("ja") && vm.VoiceProfileLanguage == "ja",
            "Rejected removal cannot move the editor to the default");
        AssertEqual(2, snackbar.ErrorCount, "A failed removal reports its own failure");
        host.OnSave = null;
        Click(surface.Row("RemoveProfileButton", "en"));
        AssertEqual("ja", vm.VoiceProfileLanguage, "Removing another row retains the active preset");
        AssertEqual(true, surface.FocusRequested(surface.Row("SelectProfileButton", "ja")), "Focus tracks the surviving preset");
        Click(surface.Row("RemoveProfileButton", "ja"));
        AssertEqual((0, "", Id(99)), (settings.LanguageVoices.Count, vm.VoiceProfileLanguage, vm.VoiceId),
            "Removing the edited row restores the original default voice");
        AssertEqual(true, surface.FocusRequested(surface.Row("SelectProfileButton", "")), "Focus follows the editor to the default");
        Click(picker.ProfileTrigger);
        AssertEqual(true, !picker.ProfilePopup.IsOpen && surface.FocusRequested(picker.ProfileTrigger),
            "Closing from the same trigger requests focus there");
        AssertEqual(start + 5, host.SaveCount, "Only two attempted additions and three attempted removals write");
        AssertEqual(0, http.GetCallCount, "Profile editing remains entirely local");
    });

    internal static Task AddLanguageFirstLayoutAsync() => RunOnStaThreadAsync(() =>
    {
        var settings = new Settings();
        foreach (var code in new[] { "en", "zh", "ja", "ru", "pt", "ko" })
            settings.LanguageVoices[code] = new VoiceProfile();
        var context = CreateContext(settings: settings);
        using var vm = new SettingsViewModel(context, settings);
        using var surface = new PickerSurface(vm);
        var picker = surface.Picker;
        var before = ((ContextProxy)(object)context).SaveCount;
        Click(picker.ProfileTrigger);
        AssertEqual(true, picker.PopupScroll.ScrollableHeight > 0, "The preset list already has a scrollbar");

        // Sample before pumping the dispatcher. Checking only after Drain misses a
        // full-width first frame followed by the scrollbar moving the codes left.
        picker.AddLanguageButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var first = Geometry();
        Drain();
        var settled = Geometry();
        AssertEqual(true, first.Right > 0 && first.Padding > 0 && Math.Abs(first.Right - settled.Right) < .5
            && Math.Abs(first.Padding - settled.Padding) < .5,
            $"The first language layout must reserve the final scrollbar space. Initial {first}, settled {settled}");
        AssertEqual(11, picker.AvailableRows.Items.Count, "All unassigned languages are present");
        AssertEqual(true, picker.PopupScroll.ScrollableHeight > 0, "The language choices overflow too");
        Click(picker.BackButton);
        AssertEqual(true, picker.AddFooter.IsVisible && picker.ProfilePopup.IsOpen, "Back returns to the same preset menu");
        AssertEqual(before, ((ContextProxy)(object)context).SaveCount, "Page changes leave the presets untouched");

        (double Right, double Padding) Geometry()
        {
            var row = surface.Row("CreateProfileButton", "de");
            var code = Descendants(row).OfType<TextBlock>().Single(text => text.Text == "de");
            var right = code.TranslatePoint(new Point(code.ActualWidth, 0), picker.PopupSurface).X;
            return (right, picker.PopupScroll.Padding.Right);
        }
    });

    internal static Task FullMenuNavigationAsync() => RunOnStaThreadAsync(() =>
    {
        var settings = new Settings();
        foreach (var code in SearchAdjustmentSuite.ExpectedLanguages)
            settings.LanguageVoices[code] = new VoiceProfile();
        var context = CreateContext(settings: settings);
        using var vm = new SettingsViewModel(context, settings);
        using var surface = new PickerSurface(vm);
        var picker = surface.Picker;
        var host = (ContextProxy)(object)context;
        var before = host.SaveCount;
        Click(picker.ProfileTrigger);
        AssertEqual(Visibility.Collapsed, picker.AddFooter.Visibility, "A full preset list offers no empty Add screen");
        Press(surface.Row("SelectProfileButton", ""), Key.Up);
        var last = surface.Row("SelectProfileButton", "it");
        AssertEqual(true, surface.FocusRequested(last) && picker.PopupScroll.VerticalOffset > 0,
            "Up wraps from the default to the last preset and brings it into view");
        Press(surface.Row("RemoveProfileButton", "it"), Key.Down);
        AssertEqual(true, surface.FocusRequested(surface.Row("SelectProfileButton", "")),
            "The remove action shares its row's position and Down wraps to the default");
        Press(surface.Row("RemoveProfileButton", "zh"), Key.Up);
        var english = surface.Row("SelectProfileButton", "en");
        AssertEqual(true, surface.FocusRequested(english), "Up on a removal action navigates by row");
        Click(english);
        AssertEqual(true, !picker.ProfilePopup.IsOpen && surface.FocusRequested(picker.ProfileTrigger),
            "Selecting an existing profile closes and restores the trigger");
        AssertEqual("en", vm.VoiceProfileLanguage, "Navigation activates only the selected language");
        AssertEqual(before, host.SaveCount, "Moving focus and switching the editor target never save");

        Click(picker.ProfileTrigger);
        Click(surface.Row("RemoveProfileButton", "zh"));
        AssertEqual(true, picker.AddFooter.IsVisible, "The first removal makes Add reachable again");
        Press(surface.Row("SelectProfileButton", ""), Key.Up);
        AssertEqual(true, surface.FocusRequested(picker.AddLanguageButton), "The footer is now the wrapped navigation target");
        Click(picker.AddLanguageButton);
        AssertEqual(1, picker.AvailableRows.Items.Count, "Only the removed language is offered");
        Click(surface.Row("CreateProfileButton", "zh"));
        AssertEqual(Visibility.Collapsed, picker.AddFooter.Visibility, "Filling the last slot removes Add immediately");
        AssertEqual("zh", vm.VoiceProfileLanguage, "Re-adding the missing preset selects it");
        AssertEqual(before + 2, host.SaveCount, "Remove and re-add each write exactly once");
        picker.DataContext = null;
        Drain();
        AssertEqual(true, !picker.ProfilePopup.IsOpen && picker.ProfileRows.Items.Count == 0 && picker.AvailableRows.Items.Count == 0,
            "Rebinding detaches the menu and both row collections");
        picker.OpenPopup();
        AssertEqual(false, picker.ProfilePopup.IsOpen, "A detached trigger cannot reopen the old service");
    });

    internal static Task WindowLifetimeAsync() => RunOnStaThreadAsync(() =>
    {
        var settings = new Settings();
        var context = CreateContext(settings: settings);
        using var vm = new SettingsViewModel(context, settings);
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        var picker = (VoiceProfileControl)view.FindName("VoiceProfilePicker");
        var scroll = new ScrollViewer { Content = view };
        var window = new Window
        {
            Content = scroll, Width = 560, Height = 340, Left = 80, Top = 80, Opacity = 0,
            ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None,
        };
        try
        {
            window.Show();
            Drain();
            picker.ProfileTrigger.BringIntoView();
            Drain();
            Click(picker.ProfileTrigger);
            AssertEqual(true, picker.ProfilePopup.IsOpen, "A visible scroll viewport permits opening");
            window.Left += 8;
            window.Width -= 20;
            Drain();
            AssertEqual(true, picker.ProfilePopup.IsOpen, "Moving and resizing with available space preserves the menu");
            var inside = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = Mouse.PreviewMouseDownEvent, Source = picker.PopupSurface, Handled = true };
            InputManager.Current.ProcessInput(inside);
            AssertEqual(true, picker.ProfilePopup.IsOpen, "A press in the native popup belongs to it");
            var outside = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = Mouse.PreviewMouseDownEvent, Source = view, Handled = true };
            InputManager.Current.ProcessInput(outside);
            Drain();
            AssertEqual(false, picker.ProfilePopup.IsOpen, "Input outside the trigger and popup dismisses it");

            Click(picker.ProfileTrigger);
            AssertEqual(true, picker.ProfilePopup.IsOpen, "The previous close released ownership");
            typeof(Window).GetMethod("OnDeactivated", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [EventArgs.Empty]);
            Drain();
            AssertEqual(false, picker.ProfilePopup.IsOpen, "Deactivation retires the separate popup");
            Click(picker.ProfileTrigger);
            AssertEqual(true, picker.ProfilePopup.IsOpen && scroll.ScrollableHeight > 0, "A reopened picker belongs to its outer scroller");
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset > 2 ? scroll.VerticalOffset - 2 : scroll.VerticalOffset + 2);
            Drain();
            AssertEqual(false, picker.ProfilePopup.IsOpen, "Scrolling the owning viewport detaches the floating preset menu");

            window.Height = 14;
            Drain();
            picker.OpenPopup();
            Drain();
            AssertEqual(false, picker.ProfilePopup.IsOpen, "A viewport too short for the popup releases the attempt");
            window.Height = 340;
            Drain();
            picker.ProfileTrigger.BringIntoView();
            Drain();
            Click(picker.ProfileTrigger);
            AssertEqual(true, picker.ProfilePopup.IsOpen, "A menu can reopen after the viewport recovers");
            window.Hide();
            Drain();
            AssertEqual(false, picker.ProfilePopup.IsOpen, "Hiding the settings view retires the menu");
            AssertEqual(0, ((ContextProxy)(object)context).SaveCount, "Window lifetime never changes the selected profile");
        }
        finally
        {
            try { picker.ClosePopup(); }
            finally { window.Close(); }
        }
    });

    internal static Task IndependentAllFiltersAsync() => RunOnStaThreadAsync(async () =>
    {
        var settings = new Settings();
        var (service, http) = TestHttpServiceProxy.Create();
        http.GetResponseJson = """{"total":0,"items":[]}""";
        var context = CreateContext(settings: settings, httpService: service);
        using var vm = new SettingsViewModel(context, settings);
        using var surface = new PickerSurface(vm);
        var options = (SearchAdjustmentControl)surface.View.FindName("SearchAdjustments");
        Click((Button)surface.View.FindName("AdjustmentButton"));
        var languages = (Panel)options.FindName("LanguageTiles");
        ToggleButton Language(string code) => languages.Children.OfType<ToggleButton>().Single(tile => (string)tile.Tag == code);
        RadioButton Radio(string name) => (RadioButton)options.FindName(name);
        Language("de").IsChecked = true;
        Language("en").IsChecked = true;
        Radio("CreationRadio").IsChecked = true;
        Radio("FemaleRadio").IsChecked = true;
        Language("").IsChecked = true;
        Drain();
        AssertEqual((0, "female", "created_at"), (vm.SearchLanguages.Count, vm.SearchTag, vm.SearchSort),
            "Language All clears only the language tiles");
        AssertEqual(0, http.GetCallCount, "Editing all three groups never submits");
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        AssertEqual("https://api.fish.audio/model?page_size=6&page_number=1&sort_by=created_at&tag=female",
            http.LastGetUrl, "Language All omits repeated language keys while preserving the tag");
        Language("de").IsChecked = true;
        Language("en").IsChecked = true;
        Radio("AllTagsRadio").IsChecked = true;
        Drain();
        AssertEnumerableEqual(new[] { "en", "de" }, vm.SearchLanguages, "Tag All leaves both language selections intact");
        AssertEqual(true, vm.SearchTag is null && vm.HasUnsubmittedSearch && vm.HasSearched, "The previous empty result remains displayed");
        AssertEqual(1, http.GetCallCount, "Tag reset changes the draft only");
        await vm.SearchVoicesCommand.ExecuteAsync(null);
        AssertEqual("https://api.fish.audio/model?page_size=6&page_number=1&sort_by=created_at&language=en&language=de",
            http.LastGetUrl, "Tag All omits only the tag");
        AssertEqual(2, http.GetCallCount, "Only the two explicit submissions reach the boundary");
        AssertEqual(0, ((ContextProxy)(object)context).SaveCount, "Filter editing and searching do not persist settings");
    });

    private sealed class PickerSurface : IDisposable
    {
        private readonly HwndSource _source;
        private IInputElement? _requested;

        // A non-activating native popup can target a row without acquiring OS focus.
        // Capture WPF's actual routed target, and consume the observation after each assertion.
        private void ObserveFocus(object sender, KeyboardFocusChangedEventArgs e) => _requested = e.NewFocus;

        internal bool FocusRequested(Button expected)
        {
            var target = _requested;
            _requested = null;
            return expected.IsKeyboardFocused || ReferenceEquals(expected, target);
        }
        internal SettingsView View { get; }
        internal VoiceProfileControl Picker { get; }

        internal PickerSurface(SettingsViewModel vm)
        {
            View = SettingsLayoutSuite.CreateThemedView(vm);
            var accent = Color.FromRgb(0x00, 0x5F, 0xB8);
            View.Resources["TextControlBorderBrushFocused"] = new SolidColorBrush(accent);
            View.Resources["TextControlSelectionHighlightColor"] = accent;
            View.Resources["AccentFillColorDefaultBrush"] = new SolidColorBrush(accent);
            View.Resources["AccentTextFillColorPrimaryBrush"] = View.Resources["AccentFillColorDefaultBrush"];
            Picker = (VoiceProfileControl)View.FindName("VoiceProfilePicker");
            Picker.LanguageSearch.SelectionBrush = new SolidColorBrush(accent);
            Picker.LanguageSearch.CaretBrush = Brushes.Black;
            Picker.PopupSurface.AddHandler(Keyboard.PreviewGotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(ObserveFocus), true);
            Picker.ProfileTrigger.AddHandler(Keyboard.PreviewGotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(ObserveFocus), true);
            var dpi = VisualTreeHelper.GetDpi(new DrawingVisual());
            _source = new HwndSource(new HwndSourceParameters("Voice picker interaction")
            {
                Width = (int)Math.Ceiling(480 * dpi.DpiScaleX), Height = (int)Math.Ceiling(1600 * dpi.DpiScaleY),
                WindowStyle = unchecked((int)0x80000000), PositionX = 100, PositionY = 100,
            });
            try
            {
                _source.RootVisual = View;
                SettingsLayoutSuite.Layout(View, 480);
            }
            catch { _source.Dispose(); throw; }
        }

        internal Button Row(string name, string code) => Descendants(Picker.PopupSurface).OfType<Button>()
            .Single(button => button.Name == name && button.Tag as string == code);

        public void Dispose()
        {
            try { Picker.ClosePopup(); Drain(); }
            finally
            {
                Picker.PopupSurface.RemoveHandler(Keyboard.PreviewGotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(ObserveFocus));
                Picker.ProfileTrigger.RemoveHandler(Keyboard.PreviewGotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(ObserveFocus));
                _source.Dispose();
            }
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject owner)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(owner); index++)
        {
            var child = VisualTreeHelper.GetChild(owner, index);
            yield return child;
            foreach (var item in Descendants(child)) yield return item;
        }
    }

    private static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Drain();
    }

    private static void Press(UIElement target, Key value)
    {
        var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, Environment.TickCount, value)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        target.RaiseEvent(key);
        Drain();
        AssertEqual(true, key.Handled, "The popup consumes its navigation key");
    }

    private static void Drain() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
}
