using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using iNKORE.UI.WPF.Modern;
using iNKORE.UI.WPF.Modern.Controls;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.View;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using static ContextProxy;
using static FavoriteVoicesSuite;
using static RuntimeOverrideScopes;
using static StaTestHost;
using static TestAssertions;

internal static class VoiceProfileSuite
{
    internal static void ProfileEditing()
    {
        var storage = SelectedSettings();
        storage.FavoriteVoiceIds = [Id(99)];
        var context = CreateContext(settings: storage);
        var host = (ContextProxy)(object)context;
        var runtime = SettingsStore.Load(context, out var lease);
        using var view = new SettingsViewModel(context, runtime, null, null, settingsWriteLease: lease);
        var search = new VoiceSearchItem { Id = Id(99), Title = "English", Languages = ["en"] };
        view.SearchResults = [search];
        view.ByIdResults = [new() { Id = Id(2), Title = "Other" }];
        view.SearchQuery = "retained";
        var saved = host.SaveCount;
        AssertEqual(false, view.AddVoiceProfile("xx"), "An unsupported code cannot create a profile");
        AssertEqual(true, view.AddVoiceProfile("en"), "Selecting a language creates its random profile");
        AssertEqual(saved + 1, host.SaveCount, "Adding a profile immediately saves exactly once");
        AssertEqual("", storage.LanguageVoices["en"].VoiceId, "Host storage distinguishes random from absent");
        AssertEqual("en", view.VoiceProfileLanguage, "Adding selects the new language");
        AssertEqual(false, view.AddVoiceProfile("en"), "Adding the same language twice cannot replace it");
        AssertEqual(saved + 1, host.SaveCount, "A duplicate does not write the profile again");
        AssertEqual(null, view.CachedVoiceId, "A random profile does not borrow the default voice");
        AssertEqual(false, search.IsApplied || view.IsSelectedVoiceFavorite, "The new editor starts unapplied");
        var reopened = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(storage))!;
        using (var next = new SettingsViewModel(CreateContext(settings: reopened), reopened))
        {
            AssertEqual("", next.VoiceProfileLanguage, "Editor selection is transient");
            AssertEqual(true, next.SelectVoiceProfile("en"), "A random profile survives reopening");
            AssertEqual(null, next.CachedVoiceId, "Reopen retains explicit random");
        }
        view.SelectVoiceCommand.Execute(search);
        AssertEqual("English", storage.LanguageVoices["en"].CachedVoice!.Title, "Apply saves the language metadata");
        AssertEqual(true, search.IsApplied && view.IsSelectedVoiceFavorite && view.FavoriteResults.Single().IsApplied,
            "Matching cards and Likes follow the edited assignment");
        saved = host.SaveCount;
        view.SelectDefaultVoiceProfile();
        AssertEqual("Selected", view.CachedVoiceTitle, "An equal ID keeps independent cached metadata");
        view.SelectVoiceProfile("en");
        AssertEqual(saved, host.SaveCount, "Switching the editor never saves settings");
        AssertEqual("English", view.CachedVoiceTitle, "Switching restores the matching cache");
        view.ApplyRefreshedCachedVoice(Id(99), new CachedVoiceInfo { Title = "Default refresh" });
        AssertEqual("English", view.CachedVoiceTitle, "Default startup refresh cannot replace an equal-ID language card");

        var before = JsonSerializer.Serialize(runtime);
        host.OnSave = () => throw new IOException("Synthetic storage failure");
        AssertEqual(false, view.AddVoiceProfile("ja"), "Failed add leaves the language available");
        AssertEqual(false, view.RemoveVoiceProfile("en"), "Failed remove keeps the profile");
        view.ClearVoiceCommand.Execute(null);
        view.SelectVoiceCommand.Execute(view.ByIdResults.Single());
        AssertEqual(before, JsonSerializer.Serialize(runtime), "All failed operations leave runtime assignments unchanged");
        AssertEqual("en", view.VoiceProfileLanguage, "Failure keeps the editor target");
        AssertEqual("English", view.CachedVoiceTitle, "Failure keeps its selected metadata");
        host.OnSave = null;

        view.SelectVoiceCommand.Execute(view.FavoriteResults.Single());
        AssertEqual("", storage.LanguageVoices["en"].VoiceId, "Matching Like card clears only this assignment");
        AssertEqual(null, storage.LanguageVoices["en"].CachedVoice, "Clearing drops the language cache");
        AssertEqual("Selected", storage.CachedVoice!.Title, "The default cache survives an equal-ID clear");
        view.SelectVoiceCommand.Execute(view.ByIdResults.Single());
        AssertEqual(Id(2), storage.LanguageVoices["en"].VoiceId, "By-ID applies to the edited language");
        view.AddVoiceProfile("zh");
        view.RemoveVoiceProfile("en");
        AssertEqual("zh", view.VoiceProfileLanguage, "Removing another language keeps the current target");
        AssertEqual(false, view.RemoveVoiceProfile(""), "The default is permanent");
        view.RemoveVoiceProfile("zh");
        AssertEqual("", view.VoiceProfileLanguage, "Removing the current language switches to the default");
        AssertEqual("Selected", view.CachedVoiceTitle, "Removing restores the default display");
        AssertEqual(true, view.AddVoiceProfile("en"), "Removed languages can be added again");
        AssertEqual(null, view.CachedVoiceId, "Recreated profiles start random");
        AssertEqual("retained", view.SearchQuery, "Editing preserves the search draft");
        AssertEqual(search, view.SearchResults.Single(), "Editing retains the original browsing card");
        AssertEnumerableEqual(new[] { Id(99) }, runtime.FavoriteVoiceIds, "Assignments never change Likes");
        SettingsStore.Retire(runtime, lease);
        AssertEqual(false, view.RemoveVoiceProfile("en"), "A retired editor cannot remove a saved profile");
    }

    internal static async Task ProfilePreviewAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = SelectedSettings();
        var (service, http) = TestHttpServiceProxy.Create();
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = false;
        http.GetAsyncHandler = (_, _, token) => { token.Register(() => canceled = true); return pending.Task; };
        var player = new TestPreviewAudioPlayer();
        var context = CreateContext(settings: settings, httpService: service);
        var runtime = SettingsStore.Load(context, out var lease);
        using var view = new SettingsViewModel(context, runtime, null, null, previewAudioPlayerFactory: () => player, settingsWriteLease: lease);
        var card = new VoiceSearchItem { Id = Id(99), Title = "English", PreviewNeedsVoiceLookup = true };
        view.SearchResults = [card];
        view.AddVoiceProfile("en");
        view.SelectVoiceCommand.Execute(card);
        var preview = view.ToggleDisplayPreviewCommand.ExecuteAsync(null);
        AssertEqual(1, http.GetCallCount, "The selected language uses its own lookup hint");
        view.SelectDefaultVoiceProfile();
        AssertEqual(true, canceled, "Equal-ID target changes still cancel preparation");
        view.RemoveVoiceProfile("en");
        view.AddVoiceProfile("en");
        view.SelectVoiceCommand.Execute(card);
        pending.SetResult(Detail(99, "Late", "https://platform.r2.fish.audio/late.mp3"));
        await preview.WaitAsync(RegressionExecution.Timeout);
        AssertEqual("English", view.CachedVoiceTitle, "A deleted profile's late response cannot resurrect old metadata");
        AssertEqual(0, http.GetAsStreamCallCount, "Retired details never start a media request");
        http.GetAsyncHandler = null;
        http.GetResponseJson = Detail(99, "Fresh", "https://platform.r2.fish.audio/fresh.mp3");
        await view.ToggleDisplayPreviewCommand.ExecuteAsync(null);
        AssertEqual("Fresh", settings.LanguageVoices["en"].CachedVoice!.Title, "Preview refresh persists only the originating language");
        AssertEqual("Selected", settings.CachedVoice!.Title, "The equal-ID default retains its independent cache");
        AssertEqual(1, player.PlayCallCount, "The refreshed sample reaches the fake player once");
        view.RemoveVoiceProfile("en");
        AssertEqual(true, view.IsDisplayVoicePreviewing, "A matching default projects accepted local playback");
        AssertEqual(1, http.GetAsStreamCallCount, "Changing profile never downloads accepted audio again");
    }

    internal static async Task RunPopupAsync()
    {
        foreach (var dark in new[] { false, true })
        foreach (var width in new[] { 320, 640 })
            await RunOnStaThreadAsync(() => PopupEditing(width, dark));
    }

    private static void PopupEditing(int width, bool dark)
    {
        var settings = new Settings();
        var context = CreateContext(settings: settings);
        using var vm = new SettingsViewModel(context, settings);
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        view.Resources.MergedDictionaries.OfType<ThemeResources>().Single().RequestedTheme = dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        ThemeManager.SetRequestedTheme(view, dark ? ElementTheme.Dark : ElementTheme.Light);
        // The hidden STA has no host Application initializing input and action accent resources.
        var accent = dark ? Color.FromRgb(0x4C, 0xC2, 0xFF) : Color.FromRgb(0x00, 0x5F, 0xB8);
        view.Resources["TextControlBorderBrushFocused"] = new SolidColorBrush(accent);
        view.Resources["TextControlSelectionHighlightColor"] = accent;
        view.Resources["AccentFillColorDefaultBrush"] = new SolidColorBrush(accent);
        view.Resources["AccentTextFillColorPrimaryBrush"] = view.Resources["AccentFillColorDefaultBrush"];
        var dpi = VisualTreeHelper.GetDpi(new DrawingVisual());
        using var source = new HwndSource(new HwndSourceParameters("Voice profile fixture")
        {
            Width = (int)Math.Ceiling(width * dpi.DpiScaleX), Height = (int)Math.Ceiling(1600 * dpi.DpiScaleY),
            WindowStyle = unchecked((int)0x80000000), PositionX = 100, PositionY = 100,
        });
        source.RootVisual = view;
        SettingsLayoutSuite.Layout(view, width);
        var picker = (VoiceProfileControl)view.FindName("VoiceProfilePicker");
        picker.LanguageSearch.SelectionBrush = new SolidColorBrush(accent);
        picker.LanguageSearch.CaretBrush = dark ? Brushes.White : Brushes.Black;
        var avatar = (RandomVoiceAvatar)view.FindName("SelectedRandomAvatar");
        var popup = picker.ProfilePopup;
        var host = (ContextProxy)(object)context;
        var before = host.SaveCount;
        try
        {
            AssertEqual(true, avatar.IsVisible && avatar.ActualWidth == 56, "The random card preserves its circular avatar slot");
            AssertRandomCardTitle();
            var toggle = (ToggleSwitch)view.FindName("AutoSelectVoiceSwitch");
            AssertEqual(true, toggle.IsOn && picker.IsVisible, "A fresh service shows the menu and enabled switch");
            Click(picker.ProfileTrigger);
            AssertEqual(true, popup.IsOpen, "A native popup opens from the compiled voice heading");
            AssertEqual(true, picker.PopupSurface.ActualWidth <= width, "The menu fits the settings viewport");
            AssertEqual(false, Row("RemoveProfileButton", "").IsVisible, "The default cannot be removed");
            var defaultWidth = Row("SelectProfileButton", "").ActualWidth;
            Click(picker.AddLanguageButton);
            AssertEnumerableEqual(SearchAdjustmentSuite.ExpectedLanguages,
                Children(picker.AvailableRows).OfType<Button>().Where(button => button.Name == "CreateProfileButton")
                    .Select(button => (string)button.Tag), "Add language offers the same languages in the same order as search");
            var search = picker.LanguageSearch;
            search.Text = "ELL";
            Drain();
            AssertEqual(true, picker.AvailableRows.Items.Count == 1 && Row("CreateProfileButton", "el").IsVisible,
                "The three-letter Greek language code resolves to el");
            search.Text = "engl";
            Drain();
            AssertEqual(1, picker.AvailableRows.Items.Count, "Search matches a language name");
            search.Text = "JPN";
            Drain();
            AssertEqual(1, picker.AvailableRows.Items.Count, "Three-letter codes are case-insensitive");
            Escape();
            AssertEqual(true, popup.IsOpen && picker.AddLanguageButton.IsVisible, "Escape returns from search to the profile menu");
            AssertEqual(defaultWidth, Row("SelectProfileButton", "").ActualWidth, "Escape restores the default row width");
            Escape();
            AssertEqual(false, popup.IsOpen, "A second Escape closes the profile popup");
            AssertEqual(before, host.SaveCount, "Opening, filtering and backing out cannot create a profile");
            Click(picker.ProfileTrigger);
            Click(picker.AddLanguageButton);
            search.Text = "EN";
            Drain();
            AssertEqual(true, Row("CreateProfileButton", "en").IsVisible, "The exact code offers the matching language");
            PressEnter();
            AssertEqual(true, popup.IsOpen && avatar.IsVisible, "Creation returns to the open menu and random card");
            AssertEqual("en", vm.VoiceProfileLanguage, "The created language is selected");
            AssertEqual(picker.AddLanguageButton.ActualWidth, Row("SelectProfileButton", "en").ActualWidth,
                "Creating a profile restores the whole row when the menu fits");
            AssertEqual(true, Children(Row("SelectProfileButton", "en")).OfType<RandomVoiceAvatar>().Single().IsVisible,
                "A random menu row has a smaller matching avatar");
            Click(picker.AddLanguageButton);
            search.Text = "en";
            Drain();
            AssertEqual(0, picker.AvailableRows.Items.Count, "An existing code must not offer a different partial match");
            PressEnter();
            AssertEqual(1, settings.LanguageVoices.Count, "Enter cannot add another language when the exact code is taken");
            Click(picker.BackButton);
            Click(Row("SelectProfileButton", "en"));
            AssertEqual(false, popup.IsOpen, "Selecting an existing profile closes the popup");
            vm.SearchResults = [new() { Id = Id(2), Title = "No cover" }];
            vm.SelectVoiceCommand.Execute(vm.SearchResults.Single());
            Drain();
            AssertEqual(false, avatar.IsVisible, "A fixed voice without a cover never shows random artwork");
            vm.ClearVoiceCommand.Execute(null);
            Drain();
            AssertEqual(true, avatar.IsVisible && settings.LanguageVoices.ContainsKey("en"), "Card clear retains the language");
            Click(picker.ProfileTrigger);
            foreach (var locale in UiLocales.All)
            {
                var resources = view.Resources.MergedDictionaries;
                var prior = resources.Single(item => item.Source?.LocalPath.Replace('\\', '/').Contains("/Languages/", StringComparison.Ordinal) == true);
                resources[resources.IndexOf(prior)] = new ResourceDictionary
                {
                    Source = new Uri(FindRepoFile($"STranslate.Plugin.Tts.FishAudio/Languages/{locale}.xaml"), UriKind.Absolute),
                };
                Drain();
                var expected = VoiceLanguagePresentation.Describe("en", (string)view.FindResource("STranslate_Plugin_Tts_FishAudio_Languages_UiLocale"));
                AssertEqual(expected.Name, AutomationProperties.GetName(picker.ProfileTrigger), "The live trigger follows the locale");
                AssertRandomCardTitle();
                AssertProfileRows();
                var avatars = new[] { "", "en" }.Select(code =>
                    Children(Row("SelectProfileButton", code)).OfType<RandomVoiceAvatar>().Single()).ToArray();
                AssertEqual(true, avatars.All(item => item.IsVisible && item.ActualWidth == 25),
                    "The default and language rows use the same smaller avatar size");
                AssertEqual(true, Math.Abs(avatars[0].TranslatePoint(default, picker.PopupSurface).X
                    - avatars[1].TranslatePoint(default, picker.PopupSurface).X) < 1, "The removal slot must not displace the portrait");
                var label = Children(Row("SelectProfileButton", "")).OfType<TextBlock>().Single(t => t.Name == "NameText");
                AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Profile_Default"), label.Text,
                    "The default row retains its localized name");
                var demand = new TextBlock { Text = label.Text, FontSize = label.FontSize, FontFamily = label.FontFamily };
                demand.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                AssertEqual(true, label.ActualWidth + 1 >= demand.DesiredSize.Width
                    || width == 320 && label.ActualHeight > demand.DesiredSize.Height,
                    $"The default must fit or wrap in a narrow menu. {locale}/{width}/{dark}: label {label.RenderSize}, " +
                    $"unwrapped {demand.DesiredSize}, popup {picker.PopupSurface.RenderSize}");
                AssertEqual(expected.Flag, Children(Row("SelectProfileButton", "en")).OfType<LanguageFlagImage>().Single().Source,
                    "The assigned language uses the same embedded atlas as search");
                AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Profile_Remove"),
                    Row("RemoveProfileButton", "en").ToolTip, "The remove tooltip tracks live localization");
            }
            toggle.SetCurrentValue(ToggleSwitch.IsOnProperty, false);
            Drain();
            AssertEqual(true, !picker.IsVisible && !popup.IsOpen && !settings.AutoSelectVoice,
                "Turning off the switch retires the open menu");
            AssertEqual(true, settings.LanguageVoices.ContainsKey("en") && vm.VoiceProfileLanguage == "",
                "Turning off auto selection edits the default and retains the preset");
            toggle.SetCurrentValue(ToggleSwitch.IsOnProperty, true);
            Drain();
            Click(picker.ProfileTrigger);
            AssertKeyboardRemoval();
            Click(picker.AddLanguageButton);
            Click(Row("CreateProfileButton", "en"));
            Click(Row("RemoveProfileButton", "en"));
            AssertEqual(true, popup.IsOpen && settings.LanguageVoices.Count == 0 && vm.VoiceProfileLanguage == "",
                "Clicking the cross removes the active language without also selecting its row");
            AssertProfileNavigation();
            picker.IsEnabled = false;
            AssertEqual(false, popup.IsOpen, "Disabling a section retires its popup");
        }
        finally { picker.ClosePopup(); Drain(); }

        void AssertProfileNavigation()
        {
            // The footer is outside the shared scroller. Comparing only a button and its
            // parent misses a stale scrollbar inset that narrows the entire list.
            string[] languages = ["en", "zh", "ko"];
            for (var count = 0; count <= languages.Length; count++)
            {
                var initial = ProfileGeometry();
                var saves = host.SaveCount;
                Click(picker.AddLanguageButton);
                if (count < languages.Length)
                {
                    AssertEqual(true, picker.PopupScroll.ScrollableHeight > 0, "Eight or more choices overflow the picker");
                    SearchAdjustmentControlSuite.AssertScrollbarExclusion(picker.PopupScroll,
                        Children(picker.AvailableRows).OfType<Button>().Where(button => button.Name == "CreateProfileButton"),
                        "Add language");
                }
                Click(picker.BackButton);
                AssertEqual(initial, ProfileGeometry(), $"Back preserves row, portrait and removal geometry with {count} presets");
                AssertEqual(saves, host.SaveCount, "Returning to the list leaves the profiles untouched");
                if (count == languages.Length) break;
                Click(picker.AddLanguageButton);
                Click(Row("CreateProfileButton", languages[count]));
            }

            (double Width, double Portrait, double? Remove) ProfileGeometry()
            {
                var row = Row("SelectProfileButton", "");
                var portrait = Children(row).OfType<RandomVoiceAvatar>().Single();
                if (picker.PopupScroll.ScrollableHeight > 0)
                {
                    // A constrained side can require a real scrollbar even with three presets.
                    SearchAdjustmentControlSuite.AssertScrollbarExclusion(picker.PopupScroll,
                        Children(picker.ProfileRows).OfType<Button>().Where(button => button.IsVisible), "Voice profiles");
                }
                else
                {
                    AssertEqual(picker.AddLanguageButton.ActualWidth, row.ActualWidth, "A fitting list spans the footer width");
                }
                return (row.ActualWidth, portrait.TranslatePoint(default, picker.PopupSurface).X,
                    settings.LanguageVoices.Count == 0 ? null : Row("RemoveProfileButton", "en").TranslatePoint(default, picker.PopupSurface).X);
            }
        }

        void AssertRandomCardTitle()
        {
            var card = (Border)view.FindName("SelectedVoiceCard");
            var captions = Children(card).OfType<TextBlock>().Where(text => text.IsVisible && !string.IsNullOrWhiteSpace(text.Text));
            AssertEnumerableEqual(new[] { (string)view.FindResource("STranslate_Plugin_Tts_FishAudio_RandomVoice") },
                captions.Select(text => text.Text), "The random card shows only its localized title");
        }

        void AssertProfileRows()
        {
            var fallback = Row("SelectProfileButton", "");
            var language = Row("SelectProfileButton", "en");
            var remove = Row("RemoveProfileButton", "en");
            foreach (var row in new[] { fallback, language })
                AssertEqual(true, Math.Abs(row.ActualWidth - picker.ProfileRows.ActualWidth) < 1,
                    "The profile button covers the full menu row including the removal slot");
            var cross = remove.TranslatePoint(new Point(remove.ActualWidth / 2, remove.ActualHeight / 2), language);
            AssertEqual(true, Math.Abs(language.ActualWidth - cross.X - 15.5) < 1 && Math.Abs(language.ActualHeight / 2 - cross.Y) < 1,
                "The removal action remains centered in its right-hand slot");
            AssertEqual(false, SettingsOverlayOwnership.IsWithin(remove, language), "Removal is independent of the selection button");
            AssertHit(fallback, cross.X, fallback);
            AssertHit(language, cross.X, remove);
            AssertHit(language, cross.X - remove.ActualWidth / 2 - 1, language);
            AssertEqual(AutomationProperties.GetName(language), AutomationProperties.GetHelpText(remove),
                "The accessible removal action identifies its language");
            AssertEqual(remove.ToolTip, AutomationProperties.GetName(remove), "The localized removal action has an accessible name");
        }

        void AssertHit(Button row, double x, Button expected)
        {
            var point = row.TranslatePoint(new Point(x, row.ActualHeight / 2), picker.PopupSurface);
            AssertEqual(true, picker.PopupSurface.InputHitTest(point) is DependencyObject hit && SettingsOverlayOwnership.IsWithin(hit, expected),
                $"The popup routes this point to {expected.Name} for {row.Tag}");
        }

        void AssertKeyboardRemoval()
        {
            var language = Row("SelectProfileButton", "en");
            var remove = Row("RemoveProfileButton", "en");
            AssertEqual(true, remove.Focusable && remove.IsTabStop && remove.IsEnabled, "The cross is a separate keyboard action");
            var saves = host.SaveCount;
            // Exercise the compiled template and native Enter handler without requiring foreground input.
            var hovered = remove.IsMouseOver;
            try
            {
                AvatarPreviewSuite.SetHover(remove, true);
                AssertEqual(view.FindResource("ButtonBackgroundPointerOver"), language.Background,
                    "Hovering the cross highlights the entire unselected language row");
            }
            finally { AvatarPreviewSuite.SetHover(remove, hovered); }
            var focused = remove.IsKeyboardFocused;
            var resting = (language.Background, ((System.Windows.Shapes.Path)remove.Content).Stroke);
            AssertNotNull(remove.FocusVisualStyle, "Keyboard navigation keeps the native focus cue on profile removal");
            try
            {
                SettingsInputInteractionSuite.SetNativeState(remove, "IsKeyboardFocusedPropertyKey", true, typeof(UIElement));
                AssertEqual(resting, (language.Background, ((System.Windows.Shapes.Path)remove.Content).Stroke),
                    "Restoring focus cannot repaint the row or emphasize the cross");
                AssertEqual(saves, host.SaveCount, "Hover and focus leave assignments intact");
                var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(remove)!, Environment.TickCount, Key.Enter)
                    { RoutedEvent = Keyboard.KeyDownEvent };
                remove.RaiseEvent(key);
                AssertEqual(true, key.Handled, "The removal button accepts Enter");
            }
            finally { SettingsInputInteractionSuite.SetNativeState(remove, "IsKeyboardFocusedPropertyKey", focused, typeof(UIElement)); }
            Drain();
            AssertEqual(saves + 1, host.SaveCount, "Keyboard removal saves exactly once");
            AssertEqual(true, popup.IsOpen && settings.LanguageVoices.Count == 0 && vm.VoiceProfileLanguage == "",
                "Enter on a cross removes just that profile and keeps the menu open on the default");
        }

        void Escape()
        {
            var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(picker.PopupSurface)!,
                Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            InputManager.Current.ProcessInput(key);
            Drain();
            AssertEqual(true, key.Handled, "The open profile popup owns Escape");
        }

        void PressEnter()
        {
            var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(picker.LanguageSearch)!,
                Environment.TickCount, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            picker.LanguageSearch.RaiseEvent(key);
            Drain();
            AssertEqual(true, key.Handled, "The language search field handles Enter locally");
        }

        Button Row(string name, string code) => Children(picker.PopupSurface).OfType<Button>()
            .Single(button => button.Name == name && button.Tag as string == code);
    }

    private static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Drain();
    }

    private static void Drain() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

    private static IEnumerable<DependencyObject> Children(DependencyObject owner)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(owner); i++)
        {
            var child = VisualTreeHelper.GetChild(owner, i);
            yield return child;
            foreach (var descendant in Children(child)) yield return descendant;
        }
    }
}
