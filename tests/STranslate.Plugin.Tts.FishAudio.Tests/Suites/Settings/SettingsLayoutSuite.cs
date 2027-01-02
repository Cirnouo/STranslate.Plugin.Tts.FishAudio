using STranslate.Plugin.Tts.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin;
using STranslate.Plugin.Tts.FishAudio.View;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using iNKORE.UI.WPF.Modern;
using iNKORE.UI.WPF.Modern.Controls;
using static ContextProxy;
using static RuntimeOverrideScopes;
using static StaTestHost;
using static TestAssertions;

internal static class SettingsLayoutSuite
{
    internal static async Task LikePresentationAsync()
    {
        foreach (var testCase in CreateLikePresentationCases())
            await testCase.Run();
    }

    internal static IReadOnlyList<(string Id, Func<Task> Run)> CreateLikePresentationCases() =>
    [
        ("cards.like/presentation/tab-presentation-and-live-locales", () => RunOnStaThreadAsync(FavoriteVoicesTabMatchesPeerTabs)),
        ("cards.like/presentation/selected-heart-shared-state", () => RunOnStaThreadAsync(SelectedVoiceHeartSharesFavoriteState)),
    ];

    internal static async Task CompactNumericGeometryAsync()
    {
        foreach (var testCase in CreateCompactNumericCases())
            await testCase.Run();
    }

    internal static IReadOnlyList<(string Id, Func<Task> Run)> CreateCompactNumericCases()
    {
        // Actual root-DPI work remains deferred until after the ink first-use boundary.
        var cases = new List<(string Id, Func<Task> Run)>();
        foreach (var (language, culture) in NumericDisplaySuite.Cultures)
        foreach (var dark in new[] { false, true })
        foreach (var dpi in new[] { 1d, 1.25, 1.5 })
        {
            var scale = dpi switch { 1 => "1", 1.25 => "1-25", _ => "1-5" };
            var id = $"numeric.geometry/compact/{language}/culture-{culture.ToLowerInvariant()}/{(dark ? "dark" : "light")}/dpi-{scale}";
            cases.Add((id, () => RunOnStaThreadAsync(() => NumericDisplaySuite.CompactGeometryForCulture(language, culture, dark, dpi))));
        }
        return cases;
    }

    internal static async Task NumericInteractionsAsync()
    {
        // Every locale retains the same shared STA and shared execution action
        // deadline. CI must not fit eight complete UI fixtures into one action.
        foreach (var (language, culture) in NumericDisplaySuite.Cultures)
            await RunOnStaThreadAsync(() => NumericDisplaySuite.KeyboardAndReload(language, culture));
    }

    // The host theme caches dispatcher-bound resources, so render these
    // compiled-view cases on one STA, as they are used in the application.
    internal static async Task CompiledViewAudioNetworkAndFoldInteractionsAsync()
    {
        foreach (var scenario in new Action[]
        {
            PcmHidesWholeBitrateCardAndMp3RestoresIt,
            ReadingNetworkSettingsAreAbsent,
            FavoriteVoicesTabMatchesPeerTabs,
            SelectedVoiceHeartSharesFavoriteState,
            PasteButtonsReserveInputSpace,
            SelectionAndPagingActionsUseBareIcons,
            () => LoudnessCardFollowsModelCapability(false),
            () => LoudnessCardFollowsModelCapability(true),
            TopPMinimumKeepsSliderTracksAligned,
            ResultTogglesKeepIndependentViewState,
            SharedVoiceCardReflectsMetadataState,
        })
        {
            var phase = System.Diagnostics.Stopwatch.StartNew();
            Console.WriteLine($"[settings-layout] {scenario.Method.Name} queued.");
            await RunOnStaThreadAsync(() =>
            {
                Console.WriteLine($"[settings-layout] {scenario.Method.Name} entered after {phase.ElapsedMilliseconds}ms.");
                scenario();
                Console.WriteLine($"[settings-layout] {scenario.Method.Name} completed after {phase.ElapsedMilliseconds}ms.");
            });
        }
        // Keep the same dispatcher and bounded per-group deadline as the
        // native template/viewport matrix grows.
        await NumericInteractionsAsync();
    }

    private static void PcmHidesWholeBitrateCardAndMp3RestoresIt()
    {
        var settings = new Settings();
        using var viewModel = new SettingsViewModel(CreateContext(settings: settings), settings);
        var view = CreateThemedView(viewModel);
        DrainBindings();
        var bitrate = BoundComboBox(view, nameof(SettingsViewModel.Mp3Bitrate));
        var card = Ancestor<SettingsCard>(bitrate);
        AssertEqual(Visibility.Visible, card.Visibility, "MP3 must show the complete bitrate setting");

        var format = BoundComboBox(view, nameof(SettingsViewModel.AudioFormat));
        AssertEnumerableEqual(new[] { "pcm", "mp3", "opus" }, format.Items.Cast<string>(), "Format order is independent of the new-service default");
        AssertEqual(1, format.SelectedIndex, "MP3 is the second choice");
        AssertEnumerableEqual(new[] { 192, 128, 64 }, bitrate.Items.Cast<int>(), "MP3 bitrates run from highest to lowest");
        AssertEqual(128, bitrate.SelectedItem, "New services select 128 kbps independently of the first MP3 choice");
        bitrate.SelectedIndex = 0;
        DrainBindings();
        AssertEqual(192, settings.Mp3Bitrate, "Selecting the highest MP3 rate persists 192 kbps");
        var opus = BoundComboBox(view, nameof(SettingsViewModel.OpusBitrate));
        var opusCard = Ancestor<SettingsCard>(opus);
        AssertEqual(Visibility.Collapsed, opusCard.Visibility, "MP3 hides the entire Opus card");
        format.SelectedItem = "opus";
        Layout(view, 320);
        AssertEqual(Visibility.Collapsed, card.Visibility, "Opus hides the entire MP3 card");
        AssertEqual(Visibility.Visible, opusCard.Visibility, "Opus exposes its own bitrate at narrow width");
        AssertEnumerableEqual(new[] { -1000, 64, 48, 32, 24 }, opus.Items.Cast<int>(), "Opus lists Auto before descending numeric rates");
        AssertEqual(-1000, opus.SelectedItem, "The first Opus selection uses Auto");
        AssertEqual(true, opus.ActualWidth > 0 && opus.TranslatePoint(new Point(opus.ActualWidth, 0), view).X <= 321,
            "The selector must fit the narrow settings area");
        opus.SelectedItem = 48;
        DrainBindings();
        AssertEqual(48, settings.OpusBitrate, "Selecting a bitrate immediately persists its kbps value");
        format.SelectedItem = "pcm";
        DrainBindings();
        AssertEqual("pcm", settings.AudioFormat, "Choosing PCM in the compiled view must update settings");
        AssertEqual(Visibility.Collapsed, card.Visibility, "PCM must collapse the entire bitrate card, including its header and spacing");
        AssertEqual(192, settings.Mp3Bitrate, "Hiding the card must preserve the chosen bitrate");
        AssertEqual(Visibility.Collapsed, opusCard.Visibility, "PCM also hides the complete Opus card");

        BoundComboBox(view, nameof(SettingsViewModel.AudioFormat)).SelectedItem = "mp3";
        DrainBindings();
        AssertEqual(Visibility.Visible, card.Visibility, "Switching back to MP3 must restore the bitrate card");
        AssertEqual(true, bitrate.IsEnabled, "The restored MP3 setting must remain usable");
        AssertEqual(192, bitrate.SelectedItem, "The restored MP3 setting must retain its value");
        Layout(view);
        AssertStandardCard(view, BoundComboBox(view, nameof(SettingsViewModel.AudioFormat)));
        format.SelectedItem = "opus";
        Layout(view);
        AssertEqual(48, opus.SelectedItem, "Returning to Opus restores its own saved selection");
        AssertStandardCard(view, opus);
    }

    private static void ResultTogglesKeepIndependentViewState()
    {
        var settings = new Settings();
        using var viewModel = new SettingsViewModel(CreateContext(settings: settings), settings) { HasSearched = true };
        var view = CreateThemedView(viewModel);
        DrainBindings();
        var search = view.FindName("VoiceSearchResultsToggle") as ToggleButton;
        var favorites = view.FindName("FavoriteVoicesToggle") as ToggleButton;
        AssertNotNull(search, "Search results must expose an icon toggle on their count row");
        AssertNotNull(favorites, "Favorite results must expose an independent icon toggle on their count row");
        var searchBody = (FrameworkElement)view.FindName("VoiceSearchResultsBody");
        var favoritesBody = (FrameworkElement)view.FindName("FavoriteVoicesBody");
        search!.ApplyTemplate();
        favorites!.ApplyTemplate();
        Layout(view);
        var countRow = (DockPanel)LogicalTreeHelper.GetParent(search);
        var count = (TextBlock)view.FindName("SearchCount");
        var favoritesCount = (TextBlock)view.FindName("FavoritesCount");
        AssertEqual((count.FontFamily, count.FontSize, count.FontWeight, count.Foreground),
            (favoritesCount.FontFamily, favoritesCount.FontSize, favoritesCount.FontWeight, favoritesCount.Foreground),
            "Favorite and search totals use the settings font and the same size, weight and theme color");
        AssertEqual(view.FontFamily, count.FontFamily, "Result totals follow the settings font");
        AssertEqual(true, countRow.IsAncestorOf(count), "The count must share the row with the fold control");
        AssertEqual(true, search.Content is System.Windows.Shapes.Path, "The fold control must contain an icon without a visible label");
        AssertEqual(true, search.TranslatePoint(new Point(), countRow).X > count.TranslatePoint(new Point(), countRow).X,
            "The fold icon must sit to the right of the count in the same row");
        AssertEqual(true, count.ActualHeight > 0, "The count must remain laid out independently of the body");
        AssertEqual(Visibility.Visible, searchBody.Visibility, "Search results start expanded");
        AssertEqual(Visibility.Visible, favoritesBody.Visibility, "Favorite results start expanded");

        // Invoke the actual native click path without opening a window or sending desktop input.
        typeof(ToggleButton).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(search, null);
        DrainBindings();
        Layout(view);
        AssertEqual(false, search.IsChecked, "Clicking the search icon must clear its expanded state");
        AssertEqual(Visibility.Collapsed, searchBody.Visibility, "Clicking the search icon must hide the whole result body");
        AssertEqual(0d, searchBody.DesiredSize.Height, "A collapsed result body must leave no list or paging space");
        AssertEqual(true, count.ActualHeight > 0, "Collapsing the results must keep the count visible in its row");
        AssertEqual(Visibility.Visible, favoritesBody.Visibility, "Collapsing search must leave favorites expanded");
        AssertEqual("Expand search results", AutomationProperties.GetName(search), "The collapsed icon must name its available action");

        viewModel.SearchQuery = "another query";
        viewModel.HasSearched = false;
        viewModel.HasSearched = true;
        viewModel.SwitchToFavoritesCommand.Execute(null);
        viewModel.SwitchToByIdCommand.Execute(null);
        viewModel.SwitchToSearchCommand.Execute(null);
        DrainBindings();
        AssertEqual(false, search.IsChecked, "Query changes and tab switches must preserve the view's search fold state");
        AssertEqual(true, favorites.IsChecked, "Query changes and tab switches must preserve the separate favorites fold state");

        var inputSource = new UnhostedInputSource();
        search.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, inputSource, 0, Key.Space) { RoutedEvent = Keyboard.KeyDownEvent });
        search.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, inputSource, 0, Key.Space) { RoutedEvent = Keyboard.KeyUpEvent });
        DrainBindings();
        AssertEqual(true, search.IsChecked, "The icon must expand through the native Space-key activation path");
        AssertEqual(Visibility.Visible, searchBody.Visibility, "Keyboard activation must restore the whole result body");
        AssertEqual("Collapse search results", AutomationProperties.GetName(search), "The expanded icon must name its available action");

        var peer = new ToggleButtonAutomationPeer(favorites);
        var toggle = (IToggleProvider)peer.GetPattern(PatternInterface.Toggle)!;
        AssertEqual(ToggleState.On, toggle.ToggleState, "Assistive technology must observe the expanded state");
        toggle.Toggle();
        DrainBindings();
        AssertEqual(ToggleState.Off, toggle.ToggleState, "Assistive technology must be able to change the fold state");
        AssertEqual(Visibility.Collapsed, favoritesBody.Visibility, "Accessible toggling must hide the favorite cards and paging together");
        AssertEqual(Visibility.Visible, searchBody.Visibility, "Accessible favorites toggling must leave search unchanged");
    }

    private static void ReadingNetworkSettingsAreAbsent()
    {
        var settings = new Settings();
        using var viewModel = new SettingsViewModel(CreateContext(settings: settings), settings);
        var view = CreateThemedView(viewModel);
        DrainBindings();
        var proxyModes = Descendants(view).OfType<ComboBox>().Where(control =>
            BindingOperations.GetBinding(control, ComboBox.SelectedItemProperty)?.Path.Path == "StreamingProxyMode");
        var proxyAddresses = Descendants(view).OfType<TextBox>().Where(control =>
            BindingOperations.GetBinding(control, TextBox.TextProperty)?.Path.Path == "StreamingProxyAddress");
        AssertEqual(0, proxyModes.Count(), "The compiled view must not contain reading connection settings");
        AssertEqual(0, proxyAddresses.Count(), "The compiled view must not contain a custom proxy address field");
        AssertEqual(false, Descendants(view).OfType<TextBlock>().Any(block => block.Text == "Reading Network"),
            "Removing the network controls must also remove their group heading");
    }

    private static void FavoriteVoicesTabMatchesPeerTabs()
    {
        var settings = new Settings();
        using var viewModel = new SettingsViewModel(CreateContext(settings: settings), settings);
        var view = CreateThemedView(viewModel);
        DrainBindings();
        var favorites = Descendants(view).OfType<Button>().Single(button => ReferenceEquals(button.Command, viewModel.SwitchToFavoritesCommand));
        var search = Descendants(view).OfType<Button>().Single(button => ReferenceEquals(button.Command, viewModel.SwitchToSearchCommand));
        var content = favorites.Content as StackPanel;
        AssertNotNull(content, "The Favorite Voices tab must have an icon and label like its peer tabs");
        var icon = content!.Children.OfType<System.Windows.Shapes.Path>().SingleOrDefault();
        AssertNotNull(icon, "The Likes tab must use a heart vector");
        AssertEqual(true, ReferenceEquals(view.FindResource("VoiceLikeHeartGeometry"), icon!.Data), "The tab shares the card heart contour");
        var referenceIcon = ((StackPanel)search.Content).Children.OfType<TextBlock>().Single(block => block.FontFamily.Source == "Segoe MDL2 Assets");
        AssertEqual(referenceIcon.FontSize, icon.Width, "Likes must retain the peer icon allocation");
        Layout(view);
        AssertEqual(true, icon.ActualHeight > 0 && icon.ActualHeight < icon.ActualWidth,
            "The centered Like silhouette stays within the peer allocation with its wider, shorter aspect");
        AssertEqual(referenceIcon.Margin, icon.Margin, "Likes must retain peer icon spacing");
        AssertEqual(Colors.Transparent, ((SolidColorBrush)icon.Fill).Color, "Inactive tab heart is outlined");
        viewModel.BrowseMode = VoiceBrowseMode.Favorites;
        DrainBindings();
        AssertEqual(Color.FromRgb(252, 61, 73), ((SolidColorBrush)icon.Fill).Color,
            "Active tab heart uses the reference red independently of its native on-accent label");
        viewModel.BrowseMode = VoiceBrowseMode.Search;
        DrainBindings();
        AssertEqual(Colors.Transparent, ((SolidColorBrush)icon.Fill).Color, "Leaving Likes restores the outline");
        foreach (var (locale, label) in new[] { ("zh-cn", "喜欢"), ("zh-tw", "喜歡"), ("ja", "いいね"), ("ko", "좋아요"), ("ru", "Нравится"), ("tr", "Beğeniler"), ("en", "Likes") })
        {
            view.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri(FindRepoFile($"STranslate.Plugin.Tts.FishAudio/Languages/{locale}.xaml"), UriKind.Absolute),
            });
            DrainBindings();
            AssertEqual(true, content.Children.OfType<TextBlock>().Any(block => block.Text == label),
                $"Changing to {locale} must update the compiled tab label");
            var support = (iNKORE.UI.WPF.Modern.Controls.SettingsCard)view.FindName("SupportCard");
            AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Support_Description"), support.Description,
                $"Changing to {locale} must update the compiled Support description");
            AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Tab_Search"), ((TextBlock)view.FindName("SearchTabLabel")).Text,
                $"Changing to {locale} must update the compiled Search label");
        }
    }

    private static void SelectedVoiceHeartSharesFavoriteState()
    {
        var id = "0123456789abcdef0123456789abcdef";
        var settings = new Settings { VoiceId = id, CachedVoice = new() { Title = "Selected voice" } };
        using var viewModel = new SettingsViewModel(CreateContext(settings: settings, pluginSettingsDirectoryPath: CreateTempDirectory()), settings);
        var matching = new VoiceSearchItem { Id = id, Title = "Matching search result" };
        viewModel.SearchResults = [matching];
        var view = CreateThemedView(viewModel);
        DrainBindings();
        Layout(view);
        var selected = Descendants(view).OfType<Button>().SingleOrDefault(button =>
            BindingOperations.GetBinding(button, Button.CommandProperty)?.Path.Path == "ToggleSelectedVoiceFavoriteCommand");
        AssertNotNull(selected, "The selected voice card must expose its own favorite action");
        AssertEqual(true, selected!.Content is System.Windows.Shapes.Path, "The selected voice favorite must use a vector heart");
        AssertNotNull(selected.Command, "The selected voice favorite command must bind to the live ViewModel");
        AssertEqual(Visibility.Visible, selected.Visibility, "A selected voice must expose its favorite heart");
        AssertEqual("Like", AutomationProperties.GetName(selected), "An unbookmarked selected voice must offer Add");
        var heart = (System.Windows.Shapes.Path)selected.Content;
        AssertEqual(true, ReferenceEquals(view.FindResource("VoiceLikeHeartGeometry"), heart.Data), "Selected and list hearts share one closed contour");
        AssertEqual(Colors.Transparent, ((SolidColorBrush)heart.Fill).Color, "An unbookmarked selected voice must show an outline heart");

        typeof(Button).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(selected, null);
        DrainBindings();
        AssertEqual(true, matching.IsFavorite, "Favoriting the selected voice must update a matching browse card");
        AssertEqual("Unlike", AutomationProperties.GetName(selected), "The selected heart must reflect the saved favorite state");
        AssertEqual(Color.FromRgb(252, 61, 73), ((SolidColorBrush)heart.Fill).Color, "A saved selected voice must show the reference-red filled heart");
        AssertEqual(1, viewModel.FavoriteCount, "The selected-card action must save through the shared favorites store");
        AssertEqual(id, settings.VoiceId, "Favoriting a selected voice must preserve the applied voice");

        viewModel.ToggleFavoriteCommand.Execute(matching);
        DrainBindings();
        AssertEqual("Like", AutomationProperties.GetName(selected), "Removing a matching browse favorite must update the selected heart");
        AssertEqual(Colors.Transparent, ((SolidColorBrush)heart.Fill).Color, "Browse removal must restore the selected heart outline");
        AssertEqual(0, viewModel.FavoriteCount, "Browse removal must remove the same persisted favorite");
        viewModel.ClearVoiceCommand.Execute(null);
        DrainBindings();
        AssertEqual(Visibility.Collapsed, selected.Visibility, "Random voice mode must hide the selected-card favorite action");
    }

    internal static void PasteButtonsReserveInputSpace()
    {
        var settings = new Settings();
        using var viewModel = new SettingsViewModel(CreateContext(settings: settings), settings);
        viewModel.BrowseMode = VoiceBrowseMode.ById;
        var view = CreateThemedView(viewModel);
        DrainBindings();
        var password = Descendants(view).OfType<PasswordBox>().Single();
        var voiceId = Descendants(view).OfType<TextBox>().Single(box =>
            BindingOperations.GetBinding(box, TextBox.TextProperty)?.Path.Path == nameof(SettingsViewModel.VoiceIdInput));
        var passwordPaste = Descendants(view).OfType<Button>().Single(button => ReferenceEquals(button.Command, viewModel.PasteApiKeyCommand));
        var voiceIdPaste = Descendants(view).OfType<Button>().Single(button => ReferenceEquals(button.Command, viewModel.PasteVoiceIdCommand));
        foreach (var width in new[] { 400d, 600d })
        {
            foreach (var filled in new[] { false, true, false })
            {
                password.Password = filled ? DraftKey : "";
                voiceId.Text = filled ? new string('f', 32) : "";
                DrainBindings();
                Layout(view, width);
                foreach (var (input, paste) in new (Control, Button)[] { (password, passwordPaste), (voiceId, voiceIdPaste) })
                {
                    var clear = (Button)view.FindName(input is PasswordBox ? "ApiKeyClearButton" : "VoiceIdClearButton");
                    var active = filled ? clear : paste;
                    AssertEqual(Visibility.Visible, active.Visibility, "Empty inputs show Paste and nonempty inputs show Clear");
                    AssertEqual(Visibility.Collapsed, (filled ? paste : clear).Visibility, "No second trailing action");
                    var left = active.TranslatePoint(new Point(), input).X;
                    AssertEqual(true, Math.Abs(input.ActualWidth - left - 32) < .1, "Both actions share the same inset");
                    AssertEqual(40d, input.Padding.Right, "Reserve just one action");
                    var textHost = input.Template.FindName("PART_ContentHost", input) as FrameworkElement;
                    AssertNotNull(textHost, "The real input template must expose its text viewport");
                    var viewport = VisualDescendants(textHost!).OfType<ScrollContentPresenter>().Single();
                    AssertEqual(true, viewport.TranslatePoint(new Point(viewport.ActualWidth, 0), input).X <= left,
                        $"At {width}px typed input must not run underneath the active action");
                }
            }
        }
        password.Password = DraftKey;
        DrainBindings();
        AssertEqual(DraftKey, viewModel.ApiKey, "Embedding Paste must preserve immediate password updates");
        var binding = BindingOperations.GetBinding(password, PasswordBoxAssistant.PasswordProperty)!;
        AssertEqual(BindingMode.TwoWay, binding.Mode, "The embedded API Key input must retain explicit TwoWay binding");
        AssertEqual(UpdateSourceTrigger.PropertyChanged, binding.UpdateSourceTrigger, "The embedded API Key input must save before focus leaves");
        var query = Descendants(view).OfType<Button>().Single(button => ReferenceEquals(button.Command, viewModel.SubmitVoiceIdCommand));
        var search = Descendants(view).OfType<Button>().Single(button => ReferenceEquals(button.Command, viewModel.SearchVoicesCommand));
        var lookupIcon = VisualDescendants(query).OfType<FontIcon>().Single();
        AssertEqual(true, lookupIcon.Visibility == Visibility.Visible && lookupIcon.ActualWidth > 0 && lookupIcon.ActualHeight > 0,
            "The idle By ID button must display its native magnifier");
        // Search is the inactive tab, so its button template need not have a visual tree yet.
        var magnifier = Descendants(search).OfType<FontIcon>().Single();
        AssertEqual(magnifier.Icon, lookupIcon.Icon, "By ID lookup must match the existing Search magnifier");
        AssertEqual(magnifier.FontSize, lookupIcon.FontSize, "Both magnifiers use the same icon size");
    }

    private static void SelectionAndPagingActionsUseBareIcons()
    {
        var id = "0123456789abcdef0123456789abcdef";
        var settings = new Settings { VoiceId = id, CachedVoice = new() { Title = "Selected voice" } };
        using var viewModel = new SettingsViewModel(CreateContext(settings: settings), settings);
        var searchItem = new VoiceSearchItem { Id = id, Title = "Search voice" };
        var byIdItem = new VoiceSearchItem { Id = id, Title = "By ID voice" };
        var favoriteItem = new VoiceSearchItem { Id = id, Title = id, HasMetadata = false };
        viewModel.SearchResults = [searchItem];
        viewModel.ByIdResults = [byIdItem];
        viewModel.FavoriteResults = [favoriteItem];
        viewModel.HasSearched = true;
        viewModel.SearchPage = 2;
        viewModel.SearchTotalPages = 3;
        viewModel.SearchHasNextPage = true;
        viewModel.FavoritePage = 2;
        viewModel.FavoriteTotalPages = 3;
        var view = CreateThemedView(viewModel);
        DrainBindings();
        foreach (var mode in new[] { VoiceBrowseMode.Search, VoiceBrowseMode.ById, VoiceBrowseMode.Favorites })
        {
            viewModel.BrowseMode = mode;
            DrainBindings();
            Layout(view);
        }
        var clear = Descendants(view).OfType<Button>().Single(button => ReferenceEquals(button.Command, viewModel.ClearVoiceCommand));
        const string clearVoiceAction = "Clear voice and use a random voice";
        AssertBareIcon(clear, "\uE711", clearVoiceAction);
        var actions = new[] { searchItem, byIdItem, favoriteItem }.Select(item =>
            VisualDescendants(view).OfType<Button>().Single(button =>
                ReferenceEquals(button.Command, viewModel.SelectVoiceCommand) && ReferenceEquals(button.CommandParameter, item))).ToArray();
        foreach (var action in actions)
        {
            AssertBareIcon(action, "\uE711", clearVoiceAction);
            AssertEqual(true, action.IsEnabled, "Every matching card, including an ID-only placeholder, must allow clearing selection");
            AssertEqual(clear.Template, action.Template, "Selected and browse selection actions must share their bare icon template");
        }
        typeof(Button).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(actions[2], null);
        DrainBindings();
        AssertEqual("", settings.VoiceId, "A matching placeholder Cross must clear the current selection");
        AssertEqual(Visibility.Collapsed, clear.Visibility, "Clearing from a browse card must retire the selected-card Cross");
        foreach (var action in actions)
        {
            AssertEqual("\uE73E", action.Content, "Clearing selection must return every browse action to Tick");
            AssertEqual("Apply", AutomationProperties.GetName(action), "An unselected card must expose the Apply action");
            AssertEqual("Apply", action.ToolTip, "An unselected Tick must expose the Apply tooltip");
        }
        AssertEqual(false, actions[2].IsEnabled, "An unselected placeholder must not apply without metadata");
        typeof(Button).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(actions[0], null);
        DrainBindings();
        AssertEqual(id, settings.VoiceId, "Tick must apply its originating voice");
        AssertEqual(Visibility.Visible, clear.Visibility, "Applying a browse voice must restore the selected-card Cross");
        foreach (var action in actions)
        {
            AssertEqual("\uE711", action.Content, "Applying a voice must synchronize every matching card to Cross");
            AssertEqual(clearVoiceAction, AutomationProperties.GetName(action), "Every matching card must expose the Clear action");
            AssertEqual(true, action.IsEnabled, "An applied placeholder must regain its enabled Cross");
        }

        foreach (var (command, glyph, name) in new[]
        {
            ((System.Windows.Input.ICommand)viewModel.PrevPageCommand, "\uE76B", "Prev"),
            (viewModel.NextPageCommand, "\uE76C", "Next"),
            (viewModel.FavoritePrevPageCommand, "\uE76B", "Prev"),
            (viewModel.FavoriteNextPageCommand, "\uE76C", "Next"),
        })
        {
            var pager = Descendants(view).OfType<Button>().Single(button => ReferenceEquals(button.Command, command));
            AssertBareIcon(pager, glyph, name);
            AssertEqual(clear.Template, pager.Template, "Both pagers must share the selection action's bare icon template");
        }
        foreach (var (mode, inputName) in new[] { (VoiceBrowseMode.Search, "PageInputBox"), (VoiceBrowseMode.Favorites, "FavoritePageInputBox") })
        {
            viewModel.BrowseMode = mode;
            DrainBindings();
            foreach (var width in new[] { 400d, 600d })
            {
                Layout(view, width);
                var input = (TextBox)view.FindName(inputName);
                var center = (StackPanel)LogicalTreeHelper.GetParent(input);
                var row = (Grid)LogicalTreeHelper.GetParent(center);
                var centerX = center.TranslatePoint(new Point(center.ActualWidth / 2, 0), row).X;
                AssertEqual(true, Math.Abs(centerX - row.ActualWidth / 2) < 0.001,
                    $"At {width}px the {mode} page input must stay centered between its chevrons");
            }
        }
        viewModel.SearchPage = 1;
        viewModel.SearchHasNextPage = false;
        viewModel.FavoritePage = 1;
        viewModel.FavoriteTotalPages = 1;
        DrainBindings();
        foreach (var command in new System.Windows.Input.ICommand[]
        {
            viewModel.PrevPageCommand, viewModel.NextPageCommand,
            viewModel.FavoritePrevPageCommand, viewModel.FavoriteNextPageCommand,
        })
            AssertEqual(Visibility.Collapsed, Descendants(view).OfType<Button>().Single(button => ReferenceEquals(button.Command, command)).Visibility,
                "Pager boundaries must still hide unavailable page actions");
    }

    private static void AssertBareIcon(Button button, string glyph, string action)
    {
        button.ApplyTemplate();
        AssertEqual(glyph, button.Content, "The action must contain only its symbol glyph");
        AssertEqual("Segoe MDL2 Assets", button.FontFamily.Source, "The action must use the native symbol font");
        AssertEqual(action, AutomationProperties.GetName(button), "The icon must expose its localized accessible action");
        AssertEqual(action, button.ToolTip, "The icon must expose its localized tooltip");
        AssertEqual(Colors.Transparent, ((SolidColorBrush)button.Background).Color, "Idle actions must have a transparent background");
        AssertEqual(new Thickness(0), button.BorderThickness, "Idle actions must have no surrounding border");
        var circle = (Border?)button.Template.FindName("BareIconSurface", button);
        AssertNotNull(circle, "The resolved action template must provide a round hover and focus surface");
        AssertEqual(true, circle!.CornerRadius.TopLeft >= button.Height / 2, "The native action surface must remain circular");
        AssertEqual(true, circle.Child is InkCenteredGlyph, "The round action surface must contain the native glyph renderer");
        AssertEqual(glyph, ((InkCenteredGlyph)circle.Child).Glyph, "The resolved template must render the exact action symbol");
        AssertEqual(false, ((InkCenteredGlyph)circle.Child).IsHitTestVisible, "The glyph must preserve the surrounding button hit target");
        AssertEqual(Colors.Transparent, ((SolidColorBrush)circle!.Background).Color, "The resolved idle template must show only the glyph");
        AssertEqual(new Thickness(0), circle.BorderThickness, "The resolved idle template must not draw a box");
        AssertNotNull(button.FocusVisualStyle, "Keyboard navigation keeps a dedicated circular focus cue");
        try
        {
            SetNativeInputState(button, "IsMouseOver", true);
            AssertEqual(true, ((SolidColorBrush)circle.Background).Color.A > 0, "Hover must resolve to a visible themed fill");
        }
        finally { SetNativeInputState(button, "IsMouseOver", false); }
        try
        {
            SetNativeInputState(button, "IsKeyboardFocused", true);
            AssertEqual(new Thickness(0), circle.BorderThickness, "A pointer or focus restoration must not paint the keyboard outline");
        }
        finally { SetNativeInputState(button, "IsKeyboardFocused", false); }
    }

    private static void SetNativeInputState(UIElement element, string name, bool value)
    {
        // Drive the native template inputs without opening a desktop window.
        var key = (DependencyPropertyKey)typeof(UIElement).GetField(name + "PropertyKey", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        element.SetValue(key, value);
        DrainBindings();
    }

    internal static Task S3ModelControlsFollowCapabilitiesInCompiledSettingsAsync() =>
        RunOnStaThreadAsync(() =>
        {
            using var network = OverrideNetworkAvailability(false);
            using var plugin = new Main();
            var settings = new Settings { Guide = GuideProgress.Completed, SelectedModel = "s2.1-pro-free", Latency = "low", Temperature = 0.55, TopP = 0.61 };
            var snackbar = new TestSnackbar();
            var context = CreateContext(settings: settings, snackbar: snackbar);
            var storage = (ContextProxy)(object)context;
            plugin.Init(context);
            var editor = plugin.GetOrCreateSettingsViewModel();
            AssertEqual(true, editor.IsFullEditor, "Model layout requires the visible formal settings page");
            var view = CreateThemedView(editor);
            Layout(view);

            var selector = BoundComboBox(view, nameof(SettingsViewModel.SelectedAvailableModel));
            var latency = BoundComboBox(view, nameof(SettingsViewModel.EffectiveLatency));
            var modelDescription = (StackPanel)Ancestor<SettingsCard>(selector).Description;
            var notice = (TextBlock)view.FindName("PricingNotice");
            var pricing = modelDescription.Children.OfType<HyperlinkButton>().Single();
            var sliders = Descendants(view).OfType<Slider>().Where(slider =>
                BindingOperations.GetBinding(slider, Slider.ValueProperty)?.Path.Path
                    is nameof(SettingsViewModel.Temperature) or nameof(SettingsViewModel.TopP)).ToArray();

            var values = new[] { (TextBlock)view.FindName("TemperatureValue"), (TextBlock)view.FindName("TopPValue") };
            void AssertSamplingDisplay(bool enabled)
            {
                var brush = view.FindResource(enabled ? "TextFillColorPrimaryBrush" : "TextFillColorDisabledBrush");
                AssertEqual(true, values.All(value => value.IsEnabled == enabled && Equals(value.Foreground, brush)),
                    "The sampling values must follow their sliders' enabled state and themed foreground");
                AssertEqual(settings.Temperature.ToString("F2"), values[0].Text, "The temperature remains readable across model changes");
                AssertEqual(settings.TopP.ToString("F2"), values[1].Text, "The Top P value remains readable across model changes");
            }

            AssertEnumerableEqual(new[] { "drama-3", "s3-pro", "s2.1-pro", "s2-pro" }, selector.Items.Cast<string>(), "The selector lists supported models in display order");
            AssertEqual("s3-pro", selector.SelectedItem as string, "Initialization selects the default before presenting the model card");
            AssertEqual(1, modelDescription.Children.OfType<TextBlock>().Count(), "The card shows the normal pricing description only");
            AssertEqual(0, snackbar.InfoCount, "Startup validation does not announce the previous model");
            AssertEqual<string?>(null, snackbar.LastWarning, "There is no reselection warning");
            AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Engine_Description"), notice.Text, "The localized pricing notice appears in model settings");
            AssertEqual("docs.fish.audio", pricing.NavigateUri.Host, "Model settings link to provider pricing");
            Layout(view, 400);
            AssertEqual(TextWrapping.Wrap, notice.TextWrapping, "The pricing notice wraps on narrow settings pages");
            AssertEqual(true, notice.TranslatePoint(new Point(notice.ActualWidth, 0), view).X <= 400,
                "The pricing notice fits on a narrow settings page");
            AssertEnumerableEqual(new[] { "normal", "balanced", "low" }, latency.Items.Cast<string>(), "All three latency choices remain available");
            AssertEqual("low", latency.SelectedItem as string, "The saved low latency remains intact");
            AssertEqual("low", settings.Latency, "Displaying the effective latency must not overwrite the saved preference");
            AssertEqual(2, sliders.Length, "Both sampling controls are present");
            AssertSamplingDisplay(false);
            AssertModelNotices(view, "s3-pro", "low");
            AssertEqual(1, storage.SaveCount, "Opening settings must not save on top of the migration");

            storage.OnSave = () => throw new InvalidOperationException("Synthetic model save failure");
            selector.SetCurrentValue(ComboBox.SelectedItemProperty, "drama-3");
            DrainBindings();
            AssertEqual("s3-pro", selector.SelectedItem as string, "Rejected choices restore the validated selection");
            AssertEqual("s3-pro", settings.SelectedModel, "A failed save must not publish the prospective model");
            AssertEqual("STranslate_Plugin_Tts_FishAudio_Model_SaveFailed", snackbar.LastError, "The failed selection explains its save failure");
            AssertModelNotices(view, "s3-pro", "low");

            storage.OnSave = null;
            selector.SetCurrentValue(ComboBox.SelectedItemProperty, "s3-pro");
            DrainBindings();
            AssertModelNotices(view, "s3-pro", "low");
            AssertEqual("low", latency.SelectedItem as string, "The paid S3 model restores the saved low latency");
            AssertEqual(true, sliders.All(slider => !slider.IsEnabled), "S3 Pro disables sampling controls");
            AssertSamplingDisplay(false);

            selector.SetCurrentValue(ComboBox.SelectedItemProperty, "s2-pro");
            DrainBindings();
            AssertModelNotices(view, "s2-pro", "low");
            AssertEqual("s2-pro", settings.SelectedModel, "The explicit choice reaches host storage");
            AssertEqual("low", latency.SelectedItem as string, "Changing models preserves the original Low preference");
            AssertEqual(true, sliders.All(slider => slider.IsEnabled), "Switching back restores the sampling controls");
            AssertSamplingDisplay(true);
            AssertEqual(0.55, settings.Temperature, "Switching models preserves the stored temperature");
            AssertEqual(0.61, settings.TopP, "Switching models preserves the stored Top P");
            AssertEqual(3, storage.SaveCount, "Only changed model choices attempt a save");
            foreach (var model in new[] { "drama-3", "s2.1-pro" })
            {
                selector.SetCurrentValue(ComboBox.SelectedItemProperty, model);
                DrainBindings();
                AssertEqual(model, settings.SelectedModel, "A supported selection reaches storage");
                AssertModelNotices(view, model, "low");
                AssertSamplingDisplay(true);
            }
            AssertEqual(5, storage.SaveCount, "Changing notice visibility adds no saves");
        });

    internal static async Task LatencyRemainsVisibleAfterModelSwitchAsync()
    {
        foreach (var savedLatency in new[] { "normal", "balanced", "low" })
            await RunOnStaThreadAsync(() => LatencyRemainsVisibleAfterModelSwitch(savedLatency));
    }

    private static void LatencyRemainsVisibleAfterModelSwitch(string savedLatency)
    {
        using var network = OverrideNetworkAvailability(false);
        using var plugin = new Main();
        var settings = new Settings { Guide = GuideProgress.Completed, Latency = savedLatency };
        var context = CreateContext(settings: settings);
        var storage = (ContextProxy)(object)context;
        plugin.Init(context);
        var editor = plugin.GetOrCreateSettingsViewModel();
        AssertEqual(true, editor.IsFullEditor, "Model layout requires the visible formal settings page");
        var view = CreateThemedView(editor);
        using var source = new HwndSource(new HwndSourceParameters("Offline latency selection fixture")
        {
            Width = 480,
            Height = 1600,
            PositionX = -10000,
            PositionY = -10000,
        });
        source.RootVisual = view;
        Layout(view, 480);

        var model = BoundComboBox(view, nameof(SettingsViewModel.SelectedAvailableModel));
        var latency = BoundComboBox(view, nameof(SettingsViewModel.EffectiveLatency));

        var description = (TextBlock)view.LatencyCard.Description;
        AssertEqual(TextWrapping.Wrap, description.TextWrapping, "The latency explanation allows line wrapping");
        AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Latency_Description"), description.Text,
            "The card describes the choices in the active language");
        if (savedLatency == "balanced")
        {
            Layout(view, 320);
            var edge = description.TranslatePoint(new Point(description.ActualWidth, 0), view);
            AssertEqual(true, description.ActualHeight > description.FontSize * 1.8 && edge.X <= 321,
                "The full latency explanation wraps within a narrow host");
            Layout(view, 480);
        }
        AssertEqual("s3-pro", model.SelectedItem as string, "A fresh service selects S3 Pro even with Drama first");
        AssertEqual(1, model.SelectedIndex, "The default selection occupies the second row");
        AssertEqual(0, storage.SaveCount, "Opening the selector cannot replace the default with the first item");
        AssertModelNotices(view, "s3-pro", savedLatency);
        if (savedLatency == "low")
        {
            model.IsDropDownOpen = true;
            try
            {
                Layout(view, 480);
                for (var index = 0; index < model.Items.Count; index++)
                {
                    var item = (ComboBoxItem)model.ItemContainerGenerator.ContainerFromIndex(index);
                    AssertNotNull(item, "The native model selector generates all four items");
                    var presenter = VisualDescendants(item).OfType<ContentPresenter>().Single(part => Equals(part.Content, model.Items[index]));
                    var labels = VisualDescendants(presenter).OfType<TextBlock>().Select(text => text.Text);
                    AssertEnumerableEqual(new[] { (string)model.Items[index] }, labels, "Each dropdown item contains only the plain model name");
                }
            }
            finally { model.IsDropDownOpen = false; }
        }
        AssertEqual(savedLatency, latency.SelectionBoxItem as string, "Paid S3 must display the saved latency");
        model.SetCurrentValue(Selector.SelectedIndexProperty, model.Items.IndexOf("s2-pro"));
        Layout(view, 480);

        AssertModelNotices(view, "s2-pro", savedLatency);
        AssertEqual("s2-pro", settings.SelectedModel, "The model switch must reach host storage");
        AssertEqual(savedLatency, latency.SelectedItem as string,
            "Switching models retains the stored preference");
        AssertEqual(savedLatency, latency.SelectionBoxItem as string, "The closed dropdown must display the effective latency");
        var label = savedLatency switch { "normal" => "Normal", "low" => "Low", _ => "Balanced" };
        var expectedText = (string)view.FindResource($"STranslate_Plugin_Tts_FishAudio_Latency_{label}");
        AssertEqual(true, VisualDescendants(latency).OfType<TextBlock>().Any(text => text.Text == expectedText),
            "The closed dropdown renders the localized label for the selected latency");
        AssertEqual(savedLatency, settings.Latency, "The model switch must not replace the saved latency preference");
        AssertEqual(1, storage.SaveCount, "The model switch must only save the model");

        model.SetCurrentValue(Selector.SelectedIndexProperty, model.Items.IndexOf("s3-pro"));
        Layout(view, 480);
        AssertModelNotices(view, "s3-pro", savedLatency);
        AssertEqual(savedLatency, latency.SelectionBoxItem as string, "Returning to paid S3 restores the saved selection");
        AssertEqual(2, storage.SaveCount, "Refreshing the visible selection must not save a latency edit");

        if (savedLatency == "low")
        {
            model.SetCurrentValue(Selector.SelectedIndexProperty, model.Items.IndexOf("s2-pro"));
            Layout(view, 480);
            AssertModelNotices(view, "s2-pro", "low");
            latency.SetCurrentValue(Selector.SelectedIndexProperty, latency.Items.IndexOf("balanced"));
            Layout(view, 480);
            AssertEqual("balanced", latency.SelectionBoxItem as string, "The dropdown still displays an explicit latency edit");
            AssertEqual("balanced", settings.Latency, "An explicit latency edit persists through the host");
            AssertModelNotices(view, "s2-pro", "balanced");
            AssertEqual(4, storage.SaveCount, "One model switch and one latency edit produce exactly two saves");
        }
    }

    private static void AssertModelNotices(SettingsView view, string model, string savedLatency)
    {
        const string prefix = "STranslate_Plugin_Tts_FishAudio_";
        var s3 = model == "s3-pro";
        foreach (var setting in new[] { "Temperature", "TopP" })
        {
            var card = (SettingsCard)view.FindName(setting + "Card");
            var limits = (Border)view.FindName(setting + "Limits");
            var text = (TextBlock)view.FindName(setting + "Notice");
            var visible = s3;
            var title = (string)view.FindResource(prefix + setting);
            AssertEqual(title, card.Header, $"{setting} retains its original header");
            AssertEqual(view.FindResource(prefix + setting + "_Description"), ((TextBlock)card.Description).Text,
                $"{model} retains the original {setting} description");
            AssertEqual(visible ? Visibility.Visible : Visibility.Collapsed, limits.Visibility, $"{model}/{setting} footer visibility");
            if (!visible) continue;
            AssertEqual(Visibility.Visible, text.Visibility, $"{model}/{setting} displays the notice text");

            const string key = "Sampling";
            var format = (string)view.FindResource(prefix + "Model_" + key);
            var expected = string.Format(format, model, title);
            AssertEqual(expected, text.Text, $"{model}/{setting} shows the localized notice for saved latency {savedLatency}");
            AssertEqual(true, text.Text.Contains(model, StringComparison.Ordinal), $"{setting} names the accepted model");
            var other = (string)view.FindResource(prefix + (setting == "Temperature" ? "TopP" : "Temperature"));
            AssertEqual(true, text.Text.Contains(title, StringComparison.Ordinal) && !text.Text.Contains(other, StringComparison.Ordinal),
                $"{model}/{setting} explains only the setting on its own card");
        }
    }

    internal static IReadOnlyList<(string Id, Func<Task> Run)> CreateModelNoticeCases()
    {
        var cases = new List<(string Id, Func<Task> Run)>();
        foreach (var locale in UiLocales.All)
        foreach (var dark in new[] { false, true })
        foreach (var dpi in new[] { 1d, 1.25, 1.5 })
        {
            var scale = dpi switch { 1 => "1", 1.25 => "1-25", _ => "1-5" };
            var id = $"settings.layout/s3-notices/{locale}/{(dark ? "dark" : "light")}/dpi-{scale}";
            cases.Add((id, () => RunOnStaThreadAsync(() => ModelNoticeLayout(locale, dark, dpi))));
        }
        return cases;
    }

    private static void ModelNoticeLayout(string locale, bool dark, double dpi)
    {
        var settings = new Settings { SelectedModel = "s3-pro", Latency = "low" };
        using var vm = new SettingsViewModel(CreateContext(settings: settings), settings);
        var view = CreateThemedView(vm);
        view.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(FindRepoFile($"STranslate.Plugin.Tts.FishAudio/Languages/{locale}.xaml"), UriKind.Absolute) });
        view.Resources.MergedDictionaries.OfType<ThemeResources>().Single().RequestedTheme = dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        ThemeManager.SetRequestedTheme(view, dark ? ElementTheme.Dark : ElementTheme.Light);
        // Realize the card template before applying the test DPI to the complete visual tree.
        Layout(view, 640);
        VisualTreeHelper.SetRootDpi(view, new DpiScale(dpi, dpi));

        var modelCard = (SettingsCard)view.FindName("SynthesisModelCard");
        var pricingNotice = (TextBlock)view.FindName("PricingNotice");
        var fields = new[] { "Temperature", "TopP" };
        var cards = fields.Select(field => (SettingsCard)view.FindName(field + "Card")).ToArray();
        var advanced = (FrameworkElement)view.FindName("FullSettings");
        AssertEqual(Visibility.Visible, advanced.Visibility, "The full editor shows the advanced settings");
        var generation = (FrameworkElement)view.FindName("GenerationSection");
        AssertEqual(true, advanced.Parent == ((FrameworkElement)modelCard.Parent).Parent && generation.Parent == advanced
            && cards.All(card => ((Grid)card.Parent).Parent == generation),
            "The standalone model selector sits alongside the group containing both sampling cards");
        AssertEqual(view.FindResource("SettingsCardDescriptionFontSize"), pricingNotice.FontSize,
            "The pricing notice uses the native card description size");

        foreach (var width in new[] { 640d, 480d, 400d, 320d })
        {
            vm.SelectedModel = "s3-pro";
            vm.SelectedLatency = "low";
            Layout(view, width);
            var context = $"{locale}/{(dark ? "dark" : "light")}/{dpi * 100}%/{width}";
            if (width <= 400)
            {
                // Exercise the real native storyboards without a desktop window.
                foreach (var card in cards.Append(modelCard))
                    AssertEqual(true, VisualStateManager.GoToState(card, "RightWrapped", false), $"{context} supports wrapped content");
                Layout(view, width);
            }
            var selector = (ComboBox)modelCard.Content;
            if (width == 640) AssertStandardCard(view, selector);
            var selectorLeft = selector.TranslatePoint(new Point(), modelCard).X;
            var modelLeft = modelCard.TranslatePoint(new Point(), view).X;
            AssertEqual(true, selector.Visibility == Visibility.Visible && selector.ActualWidth > 0 && selectorLeft >= 0
                && selectorLeft + selector.ActualWidth <= modelCard.ActualWidth + .01
                && modelLeft >= 0 && modelLeft + modelCard.ActualWidth <= width + .01,
                $"{context} the model selector stays inside its card and the viewport");
            CheckFooters("s3-pro", "low");

            vm.SelectedLatency = "balanced";
            Layout(view, width);
            CheckFooters("s3-pro", "balanced");

            vm.SelectedModel = "s2-pro";
            Layout(view, width);
            CheckFooters("s2-pro", "balanced");

            void CheckFooters(string model, string latency)
            {
                AssertModelNotices(view, model, latency);
                foreach (var field in fields)
                    CheckFooter(field, width, $"{context}/{model}/{latency}/{field}");
            }
        }

        void CheckFooter(string field, double width, string context)
        {
            var card = (SettingsCard)view.FindName(field + "Card");
            var host = (Grid)card.Parent;
            var limits = (Border)view.FindName(field + "Limits");
            var surface = host.Children.OfType<Border>().Single(border => border != limits);
            var text = (TextBlock)view.FindName(field + "Notice");
            var icon = ((DockPanel)limits.Child).Children.OfType<FontIcon>().Single();
            Rect Bounds(FrameworkElement element) => new(element.TranslatePoint(new Point(), host), element.RenderSize);

            AssertEqual(host, limits.Parent, $"{context} the footer belongs to the affected card surface");
            AssertEqual(limits.Child, text.Parent, $"{context} the explanation is inside the footer");
            AssertEqual(host.RenderSize, surface.RenderSize, $"{context} the surface extends behind both rows");
            AssertEqual(true, surface.Background is SolidColorBrush { Color.A: > 0, Opacity: > 0 }
                && surface.BorderBrush is not null && surface.BorderThickness.Top > 0,
                $"{context} the native card background and stroke resolve in the active theme");
            if (limits.Visibility == Visibility.Collapsed)
            {
                AssertEqual(0d, limits.DesiredSize.Height, $"{context} inactive notices reserve no space");
                AssertEqual(card.ActualHeight, host.ActualHeight, $"{context} the surface shrinks to the native card alone");
                return;
            }

            AssertEqual(true, limits.BorderBrush is not null && limits.BorderThickness.Top > 0
                && icon.Visibility == Visibility.Visible && icon.ActualWidth > 0,
                $"{context} the notice has a visible divider and information icon");
            var row = Bounds(limits);
            var input = Bounds((FrameworkElement)card.Content);
            var details = Bounds((FrameworkElement)card.Description);
            AssertEqual(true, row.Top >= Math.Max(input.Bottom, details.Bottom) - .01 && row.Bottom <= host.ActualHeight + .01,
                $"{context} the notice is below the description and control");
            AssertEqual(true, input.Left >= 0 && input.Right <= host.ActualWidth + .01 && input.Width > 0,
                $"{context} the control stays inside the card");
            AssertEqual(true, Math.Abs(row.Left - 17) < .01 && Math.Abs(host.ActualWidth - row.Right - 17) < .01
                && host.TranslatePoint(new Point(host.ActualWidth, 0), view).X <= width + .01,
                $"{context} the divider spans the full settings width inside the card insets");
            var bounds = Bounds(text);
            AssertEqual(true, Bounds(icon).Right <= bounds.Left && icon.IsEnabled && text.IsEnabled,
                $"{context} the icon and explanation remain readable beside a disabled control");
            AssertEqual(pricingNotice.FontSize, text.FontSize, $"{context} uses the same size as the pricing notice");
            AssertEqual(FontWeights.Normal, text.FontWeight, $"{context} uses regular description weight");
            var actualDpi = VisualTreeHelper.GetDpi(text);
            AssertEqual((dpi, dpi), (actualDpi.DpiScaleX, actualDpi.DpiScaleY), $"{context} notice inherits actual root DPI");
            AssertEqual(view.FindResource("TextFillColorSecondaryBrush"), text.Foreground, $"{context} notices use themed secondary text");
            AssertEqual(TextWrapping.Wrap, text.TextWrapping, $"{context} localized notices wrap");
            AssertEqual(true, bounds.Left > row.Left && Math.Abs(bounds.Right - row.Right) < .01
                && bounds.Top >= row.Top && bounds.Bottom <= row.Bottom + .01, $"{context} the text uses the full space beside the icon");
            var full = new TextBlock
            {
                Text = text.Text, TextWrapping = TextWrapping.Wrap, Language = text.Language,
                FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight,
                FontStyle = text.FontStyle, FontStretch = text.FontStretch,
            };
            VisualTreeHelper.SetRootDpi(full, actualDpi);
            full.Measure(new Size(bounds.Width, double.PositiveInfinity));
            AssertEqual(true, bounds.Height > 0 && bounds.Height + .01 >= full.DesiredSize.Height,
                $"{context} the complete wrapped notice fits without vertical clipping");
        }
    }

    private static void LoudnessCardFollowsModelCapability(bool stored)
    {
        var settings = new Settings { NormalizeLoudness = stored, SelectedModel = FishAudioModelPolicy.Drama3Model };
        using var viewModel = new SettingsViewModel(CreateContext(settings: settings), settings);
        var view = CreateThemedView(viewModel);
        DrainBindings();
        var toggle = Descendants(view).OfType<ToggleSwitch>().Single(control =>
            BindingOperations.GetBinding(control, ToggleSwitch.IsOnProperty)?.Path.Path == nameof(SettingsViewModel.NormalizeLoudness));
        var card = Ancestor<SettingsCard>(toggle);
        AssertEqual(Visibility.Collapsed, card.Visibility, "Drama 3 must hide the entire unavailable loudness card");
        AssertEqual(stored, settings.NormalizeLoudness, "Hiding loudness must preserve its saved value");
        viewModel.SelectedModel = FishAudioModelPolicy.S3ProModel;
        DrainBindings();
        AssertEqual(Visibility.Visible, card.Visibility, "S3 Pro exposes loudness normalization");
        AssertEqual(stored, toggle.IsOn, "S3 Pro honors a stored off as well as the default on");
        viewModel.SelectedModel = FishAudioModelPolicy.S21ProModel;
        DrainBindings();
        AssertEqual(Visibility.Visible, card.Visibility, "S2.1 must restore the supported loudness card");
        AssertEqual(true, toggle.IsEnabled, "The restored loudness setting must be usable");
        AssertEqual(stored, toggle.IsOn, "The restored setting must display its saved value");
    }

    private static void TopPMinimumKeepsSliderTracksAligned()
    {
        var settings = new Settings { SelectedModel = FishAudioModelPolicy.S2ProModel };
        using var viewModel = new SettingsViewModel(CreateContext(settings: settings), settings);
        var view = CreateThemedView(viewModel);
        DrainBindings();
        var topP = Descendants(view).OfType<Slider>().Single(control =>
            BindingOperations.GetBinding(control, Slider.ValueProperty)?.Path.Path == nameof(SettingsViewModel.TopP));
        var temperature = Descendants(view).OfType<Slider>().Single(control =>
            BindingOperations.GetBinding(control, Slider.ValueProperty)?.Path.Path == nameof(SettingsViewModel.Temperature));
        Slider.MinimizeValue.Execute(null, topP);
        Slider.MinimizeValue.Execute(null, temperature);
        DrainBindings();
        AssertEqual(0.05, topP.Value, "The real Top P control must stop at the client-supported minimum");
        AssertEqual(0.05, viewModel.TopP, "The minimum UI value must reach the ViewModel");
        AssertEqual(0d, temperature.Value, "The Top P minimum must not change Temperature's zero endpoint");
        foreach (var width in new[] { 400d, 600d })
        {
            Layout(view, width);
            var topTrack = (Track)topP.Template.FindName("PART_Track", topP);
            var temperatureTrack = (Track)temperature.Template.FindName("PART_Track", temperature);
            AssertEqual(180d, topP.Width, "Top P must retain the existing slider width");
            AssertEqual(temperatureTrack.ActualWidth, topTrack.ActualWidth, $"At {width}px both slider tracks must retain identical bounds");
            AssertEqual(true, topTrack.Thumb.ActualWidth > 0, "The compiled slider must lay out its native thumb");
            var topLeft = topTrack.TranslatePoint(new Point(), view).X;
            var temperatureLeft = temperatureTrack.TranslatePoint(new Point(), view).X;
            AssertEqual(true, Math.Abs(topLeft - temperatureLeft) < 0.001, $"At {width}px Top P and Temperature tracks must start in the same column");
            var topThumb = topTrack.Thumb.TranslatePoint(new Point(topTrack.Thumb.ActualWidth / 2, 0), view).X;
            var temperatureThumb = temperatureTrack.Thumb.TranslatePoint(new Point(temperatureTrack.Thumb.ActualWidth / 2, 0), view).X;
            AssertEqual(true, Math.Abs(topThumb - temperatureThumb) < 0.001, $"At {width}px the two minimum thumbs must align at the same left endpoint");
        }
    }

    private static void SharedVoiceCardReflectsMetadataState()
    {
        var settings = new Settings();
        using var viewModel = new SettingsViewModel(CreateContext(settings: settings), settings);
        var item = new VoiceSearchItem
        {
            Id = "0123456789abcdef0123456789abcdef", Title = "0123456789abcdef0123456789abcdef",
            HasMetadata = false, IsLoadingMetadata = true, IsFavorite = true,
        };
        viewModel.ByIdResults = [item];
        viewModel.SwitchToByIdCommand.Execute(null);
        var view = CreateThemedView(viewModel);
        DrainBindings();
        Layout(view);
        var results = Descendants(view).OfType<ItemsControl>().Single(control =>
            BindingOperations.GetBinding(control, ItemsControl.ItemsSourceProperty)?.Path.Path == nameof(SettingsViewModel.ByIdResults));
        var buttons = VisualDescendants(results).OfType<Button>().ToList();
        var apply = buttons.Single(button => ReferenceEquals(button.Command, viewModel.SelectVoiceCommand));
        var favorite = buttons.Single(button => ReferenceEquals(button.Command, viewModel.ToggleFavoriteCommand));
        var preview = buttons.Single(button => ReferenceEquals(button.Command, viewModel.ToggleSearchItemPreviewCommand));
        foreach (var button in new[] { apply, favorite, preview })
            AssertEqual(true, ReferenceEquals(item, button.CommandParameter), "Every shared-card action must receive its originating item");
        AssertEqual(false, apply.IsEnabled, "An ID-only placeholder must not be applied before details load");
        AssertEqual(true, favorite.IsEnabled, "A loading or failed favorite must remain removable");
        AssertEqual(Visibility.Collapsed, Ancestor<Grid>(preview).Visibility, "A placeholder without sample audio must hide preview");
        var loading = VisualDescendants(results).OfType<TextBlock>().Single(block => block.Text == "Loading voice details…");
        AssertEqual(Visibility.Visible, Ancestor<StackPanel>(loading).Visibility, "A pending card must show the localized loading line");

        item.IsLoadingMetadata = false;
        item.MetadataError = "Voice details are temporarily unavailable.";
        DrainBindings();
        AssertEqual(Visibility.Collapsed, Ancestor<StackPanel>(loading).Visibility, "Completion must retire the loading line");
        var error = VisualDescendants(results).OfType<TextBlock>().Single(block => block.Text == "Voice details are temporarily unavailable.");
        AssertEqual(Visibility.Visible, error.Visibility, "A failed detail lookup must remain visible on its originating card");
        AssertEqual(false, apply.IsEnabled, "A failed placeholder must remain unavailable for Apply");
        AssertEqual(true, favorite.IsEnabled, "A failed placeholder must still allow removal");

        item.MetadataError = null;
        item.Title = "Loaded voice";
        item.HasMetadata = true;
        DrainBindings();
        AssertEqual(Visibility.Collapsed, error.Visibility, "A successful retry must clear the previous card error");
        AssertEqual(true, apply.IsEnabled, "Loaded metadata must make Apply available without recreating the card");
    }

    private static void AssertStandardCard(SettingsView view, FrameworkElement input)
    {
        var card = Ancestor<SettingsCard>(input);
        var reference = Ancestor<SettingsCard>(BoundComboBox(view, nameof(SettingsViewModel.EffectiveLatency)));
        AssertEqual(true, card.HeaderIcon is FontIcon, "Each new setting must use the existing FontIcon header column");
        var icon = (FontIcon)card.HeaderIcon;
        var referenceIcon = (FontIcon)reference.HeaderIcon;
        AssertEqual(referenceIcon.FontSize, icon.FontSize, "New card icons must inherit the same size as existing settings");
        AssertEqual(reference.Padding, card.Padding, "New cards must retain the existing SettingsCard padding");
        var header = VisualDescendants(card).OfType<TextBlock>().First(block => block.Text == card.Header?.ToString());
        var referenceHeader = VisualDescendants(reference).OfType<TextBlock>().First(block => block.Text == reference.Header?.ToString());
        AssertEqual(referenceHeader.TranslatePoint(new Point(), reference).X, header.TranslatePoint(new Point(), card).X,
            "New card titles must align with the existing title column");
        AssertEqual(referenceIcon.TranslatePoint(new Point(), reference).X, icon.TranslatePoint(new Point(), card).X,
            "New card icons must align with the existing icon column");
        AssertEqual(true, input.TranslatePoint(new Point(), card).X > header.TranslatePoint(new Point(), card).X,
            "At a normal settings width the control must share the horizontal card row");
    }

    private static ComboBox BoundComboBox(DependencyObject root, string property) =>
        Descendants(root).OfType<ComboBox>().Single(control =>
            BindingOperations.GetBinding(control, ComboBox.SelectedItemProperty)?.Path.Path == property);

    private static T Ancestor<T>(DependencyObject child) where T : DependencyObject
    {
        for (var parent = LogicalTreeHelper.GetParent(child); parent is not null; parent = LogicalTreeHelper.GetParent(parent))
            if (parent is T match)
                return match;
        throw new InvalidOperationException($"The compiled input must belong to a {typeof(T).Name}");
    }

    private static void AddLanguageResources(FrameworkElement view) =>
        view.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri(FindRepoFile("STranslate.Plugin.Tts.FishAudio/Languages/en.xaml"), UriKind.Absolute),
        });

    internal static SettingsView CreateThemedView(SettingsViewModel viewModel)
    {
        var view = new SettingsView { DataContext = viewModel };
        ApplyTheme(view);
        return view;
    }

    internal static void ApplyTheme(FrameworkElement view)
    {
        view.Resources.MergedDictionaries.Add(new ThemeResources { RequestedTheme = ApplicationTheme.Light });
        view.Resources.MergedDictionaries.Add(new XamlControlsResources());
        AddLanguageResources(view);
        ThemeManager.SetRequestedTheme(view, ElementTheme.Light);
    }

    internal static void ApplyBrowseTabStyle(SettingsView view, IEnumerable<Button> tabs)
    {
        // The test STA has no host Application. The inline styles resolved their
        // StaticResource base before the view received the host theme resources.
        var buttonStyle = (Style)view.FindResource(typeof(Button));
        foreach (var tab in tabs)
        {
            var installed = new Style(typeof(Button), buttonStyle);
            foreach (var setter in tab.Style.Setters) installed.Setters.Add(setter);
            foreach (var trigger in tab.Style.Triggers) installed.Triggers.Add(trigger);
            tab.Style = installed;
        }
    }

    internal static void Layout(FrameworkElement view, double width = 600)
    {
        view.Measure(new Size(width, double.PositiveInfinity));
        view.Arrange(new Rect(0, 0, width, view.DesiredSize.Height));
        view.UpdateLayout();
        DrainBindings();
        view.UpdateLayout();
    }

    private static void DrainBindings() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

    private sealed class UnhostedInputSource : PresentationSource
    {
        public override Visual RootVisual { get; set; } = null!;
        public override bool IsDisposed => false;
        protected override CompositionTarget GetCompositionTargetCore() => null!;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }

    private static IEnumerable<DependencyObject> VisualDescendants(DependencyObject root)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (var descendant in VisualDescendants(child))
                yield return descendant;
        }
    }
}
