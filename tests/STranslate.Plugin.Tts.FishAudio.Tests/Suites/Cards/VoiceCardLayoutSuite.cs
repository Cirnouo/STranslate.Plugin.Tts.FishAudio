using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Media.Imaging;
using iNKORE.UI.WPF.Modern;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.Converter;
using STranslate.Plugin.Tts.FishAudio.View;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using static ContextProxy;
using static StaTestHost;
using static TestAssertions;

internal static class VoiceCardLayoutSuite
{
    internal static async Task RunAllAsync(string? proofDirectory = null)
    {
        foreach (var testCase in CreateCases(proofDirectory))
            await testCase.Run();
    }

    // Metadata creation never constructs a WPF fixture or starts the shared dispatcher.
    // Static contexts retain their IDs/order; each behavior owner gets an equivalent fresh fixture.
    internal static IReadOnlyList<(string Id, Func<Task> Run)> CreateCases(string? proofDirectory = null)
    {
        var cases = new List<(string Id, Func<Task> Run)>
        {
            ("cards.layout/cold-construction", RunColdConstructionAsync),
        };
        foreach (var locale in UiLocales.All)
        foreach (var dark in new[] { false, true })
        foreach (var dpi in new[] { 1d, 1.25, 1.5 })
        foreach (var width in new[] { 320d, 400, 480, 640 })
        foreach (var mode in new[] { VoiceBrowseMode.Search, VoiceBrowseMode.ById, VoiceBrowseMode.Favorites })
        {
            var id = $"cards.layout/{ContextId(locale, dark, dpi, width, mode)}";
            cases.Add((id, () => RunOnStaThreadAsync(() => InspectCards(width, dpi, dark, locale, mode, proofDirectory))));
        }

        foreach (var group in new[] { "description", "headers" })
        foreach (var dark in new[] { false, true })
        foreach (var dpi in new[] { 1d, 1.25, 1.5 })
        foreach (var width in new[] { 320d, 400, 480, 640 })
        foreach (var mode in new[] { VoiceBrowseMode.Search, VoiceBrowseMode.ById, VoiceBrowseMode.Favorites })
            AddBehavior(group, width, dpi, dark, mode,
                group == "description" ? fixture => InspectDescriptions(fixture, proofDirectory) : InspectRuntimeHeaders);

        foreach (var dark in new[] { false, true })
        foreach (var dpi in new[] { 1d, 1.25, 1.5 })
        foreach (var width in new[] { 320d, 640 })
        foreach (var mode in new[] { VoiceBrowseMode.Search, VoiceBrowseMode.ById, VoiceBrowseMode.Favorites })
            AddBehavior("tags", width, dpi, dark, mode, InspectVoiceTags);

        foreach (var dark in new[] { false, true })
        foreach (var dpi in new[] { 1d, 1.25, 1.5 })
        foreach (var mode in new[] { VoiceBrowseMode.Search, VoiceBrowseMode.ById, VoiceBrowseMode.Favorites })
            AddBehavior("inheritance", 400, dpi, dark, mode, InspectInheritance);

        foreach (var dark in new[] { false, true })
        foreach (var mode in new[] { VoiceBrowseMode.Search, VoiceBrowseMode.ById, VoiceBrowseMode.Favorites })
            AddBehavior("date", 400, 1.25, dark, mode, InspectDates);

        foreach (var mode in new[] { VoiceBrowseMode.Search, VoiceBrowseMode.ById, VoiceBrowseMode.Favorites })
            AddBehavior("tooltip", 400, 1, false, mode, InspectTooltips);

        foreach (var dark in new[] { false, true })
        foreach (var mode in new[] { VoiceBrowseMode.Search, VoiceBrowseMode.ById, VoiceBrowseMode.Favorites })
            AddBehavior("loading", 320, 1.25, dark, mode, InspectLoading);
        return cases;

        void AddBehavior(string group, double width, double dpi, bool dark, VoiceBrowseMode mode, Action<CardFixture> inspect)
        {
            var id = $"cards.layout.{group}/{ContextId("en", dark, dpi, width, mode)}";
            cases.Add((id, () => RunOnStaThreadAsync(() => WithCards(width, dpi, dark, "en", mode, inspect))));
        }
    }

    private static string ContextId(string locale, bool dark, double dpi, double width, VoiceBrowseMode mode)
    {
        var scale = dpi switch { 1 => "1", 1.25 => "1-25", _ => "1-5" };
        var browse = mode switch { VoiceBrowseMode.Search => "search", VoiceBrowseMode.ById => "by-id", _ => "favorites" };
        return $"{locale}/{(dark ? "dark" : "light")}/dpi-{scale}/width-{width:0}/{browse}";
    }

    private static Task RunColdConstructionAsync() => RunOnStaThreadAsync(() =>
    {
        using var vm = new SettingsViewModel(CreateContext(), new Settings());
        SettingsLayoutSuite.Layout(SettingsLayoutSuite.CreateThemedView(vm), 400);
    }, RegressionExecution.Timeout);

    private static void WithCards(double width, double dpi, bool dark, string locale, VoiceBrowseMode mode, Action<CardFixture> inspect)
    {
        var settings = new Settings { VoiceId = AppliedKey, CachedVoice = new()
        {
            Title = "Morning monologue · a long example voice title for ellipsis geometry",
            Description = "A clear and natural narrative voice. " + new string('x', 200),
            AuthorName = "Example author with a very long name that should remain on one line",
            Languages = new[] { "en", "zh", "ja", "ko", "de", "fr", "es", "pt", "ru", "tr" },
            CreatedAt = VoiceCreationDateSuite.Date, TaskCount = 128600,
            SampleAudioUrl = "https://example.invalid/sample.mp3"
        } };
        using var vm = new SettingsViewModel(CreateContext(settings: settings), settings);
        var cover = FindRepoFile("STranslate.Plugin.Tts.FishAudio/Assets/Flags/language.png");
        vm.CachedVoiceCoverUrl = cover;
        var card = new VoiceSearchItem
        {
            Id = AppliedKey, Title = settings.CachedVoice.Title, Description = settings.CachedVoice.Description,
            AuthorName = settings.CachedVoice.AuthorName, Languages = settings.CachedVoice.Languages,
            CreatedAt = VoiceCreationDateSuite.Date, TaskCount = 128600, CoverUrl = cover,
            SampleAudioUrl = settings.CachedVoice.SampleAudioUrl,
        };
        vm.SearchResults = [card]; vm.ByIdResults = [card]; vm.FavoriteResults = [card]; vm.HasSearched = true;
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        view.SetResourceReference(Control.ForegroundProperty, "TextFillColorPrimaryBrush");
        view.SetResourceReference(Control.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        var language = view.Resources.MergedDictionaries.Single(item => item.Source?.LocalPath.Replace('\\', '/').Contains("/Languages/", StringComparison.Ordinal) == true);
        view.Resources.MergedDictionaries.Remove(language);
        view.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(FindRepoFile($"STranslate.Plugin.Tts.FishAudio/Languages/{locale}.xaml"), UriKind.Absolute) });
        view.Resources.MergedDictionaries.OfType<ThemeResources>().Single().RequestedTheme = dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        ThemeManager.SetRequestedTheme(view, dark ? ElementTheme.Dark : ElementTheme.Light);
        var desktopScale = VisualTreeHelper.GetDpi(new DrawingVisual());
        using var source = new HwndSource(new HwndSourceParameters("Fish Audio dated card fixture")
        {
            Width = (int)Math.Ceiling(width * desktopScale.DpiScaleX), Height = (int)Math.Ceiling(1600 * desktopScale.DpiScaleY),
            WindowStyle = unchecked((int)0x80000000), PositionX = 120, PositionY = 120,
        });
        source.RootVisual = view;
        SettingsLayoutSuite.Layout(view, width);
        typeof(VisualTreeHelper).GetMethod("SetRootDpi", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [view, new DpiScale(dpi, dpi)]);
        vm.BrowseMode = mode;
        SettingsLayoutSuite.Layout(view, width);
        typeof(VisualTreeHelper).GetMethod("SetRootDpi", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [view, new DpiScale(dpi, dpi)]);
        SettingsLayoutSuite.Layout(view, width);
        var tags = Visuals(view).OfType<VoiceLanguageTags>().Where(IsPresented).ToArray();
        AssertEqual(2, tags.Length, "Selected and active browse card must both be present");
        inspect(new CardFixture(width, dpi, dark, locale, mode, vm, card, view, tags));
        AssertEqual(AppliedKey, vm.VoiceId, "Presentation changes do not apply/clear selection");
    }

    private sealed record CardFixture(double Width, double Dpi, bool Dark, string Locale, VoiceBrowseMode Mode,
        SettingsViewModel ViewModel, VoiceSearchItem Card, SettingsView View, VoiceLanguageTags[] Tags)
    {
        internal IEnumerable<CardParts> Parts()
        {
            var vm = ViewModel;
            var card = Card;
            foreach (var tag in Tags)
            {
                var selected = ReferenceEquals(tag.DataContext, vm);
                var cardRoot = CardBorder(tag);
                var title = Visuals(cardRoot).OfType<Button>().Single(button => ReferenceEquals(button.Command, vm.CopyVoiceIdCommand));
                var action = Visuals(cardRoot).OfType<Button>().Single(button => ReferenceEquals(button.Command, selected ? vm.ClearVoiceCommand : vm.SelectVoiceCommand));
                var description = VoiceDescriptionSuite.BoundLine(cardRoot, selected ? nameof(vm.CachedVoiceDescription) : nameof(card.Description));
                var author = BoundText(cardRoot, selected ? nameof(vm.CachedVoiceAuthor) : nameof(card.AuthorName));
                var date = BoundText(cardRoot, selected ? nameof(vm.CachedVoiceCreatedAt) : nameof(card.CreatedAt));
                var titleRow = (DockPanel)VisualTreeHelper.GetParent((StackPanel)VisualTreeHelper.GetParent(action));
                var metadata = (StackPanel)VisualTreeHelper.GetParent(tag);
                var actions = (StackPanel)VisualTreeHelper.GetParent(action);
                yield return new CardParts(selected, tag, cardRoot, title, action, description, author, date, titleRow, metadata, actions);
            }
        }
    }

    private sealed record CardParts(bool Selected, VoiceLanguageTags Tag, Border CardRoot, Button Title, Button Action,
        VoiceDescriptionLine Description, TextBlock Author, TextBlock Date, DockPanel TitleRow, StackPanel Metadata, StackPanel Actions);

    private static void InspectCards(double width, double dpi, bool dark, string locale, VoiceBrowseMode mode, string? proofDirectory) =>
        WithCards(width, dpi, dark, locale, mode, fixture =>
        {
            var vm = fixture.ViewModel;
            var card = fixture.Card;
            var view = fixture.View;
            foreach (var part in fixture.Parts())
            {
                var (selected, tag, cardRoot, title, action, description, author, date, titleRow, metadata, actions) = part;
                AssertEqual(dpi, VisualTreeHelper.GetDpi(date).DpiScaleX, "Date text inherits the requested visual-root DPI");
                AssertEqual(true, Math.Abs(title.TranslatePoint(new Point(0, title.ActualHeight / 2), cardRoot).Y - action.TranslatePoint(new Point(0, action.ActualHeight / 2), cardRoot).Y) <= 1,
                    "Voice title and actions share the same row center while the copy target retains native text height");
                AssertEqual(((TextBlock)title.Content).ActualHeight, title.ActualHeight, "Title copy target remains exactly the native text height");
                AssertEqual(true, actions.TranslatePoint(new Point(actions.ActualWidth, 0), metadata).X <= metadata.ActualWidth + 1, "Actions fit inside the content column");
                AssertEqual(true, title.ActualWidth > 0 && title.ActualWidth + actions.ActualWidth <= titleRow.ActualWidth + 1, "Long title has a finite viewport beside actions");
                var preview = (TextBlock)description.Child;
                AssertEqual(true, description.ActualWidth <= metadata.ActualWidth && preview.ActualWidth <= description.ActualWidth,
                    "The description fits the metadata column at every width and DPI");
                VoiceDescriptionSuite.AssertShortened(preview, (selected ? vm.CachedVoiceDescription : card.Description)!);
                AssertEqual(true, author.TextTrimming == TextTrimming.CharacterEllipsis && author.ActualWidth <= metadata.ActualWidth, "Long author remains in a finite ellipsizing row");
                AssertInlineHeader(title, author, actions, cardRoot);
                AssertEqual(true, date.TranslatePoint(new Point(), metadata).Y > author.TranslatePoint(new Point(), metadata).Y, "Statistics/date have their own row below the inline header");
                AssertEqual(true, Math.Abs(date.TranslatePoint(new Point(date.ActualWidth, 0), metadata).X - metadata.ActualWidth) <= 1, "Date aligns to the full content column's right edge");
                AssertEqual(true, Math.Abs(tag.ActualWidth - metadata.ActualWidth) <= 1, "Languages use the full content width under the title actions");
                AssertEqual(VoiceCreationDateConverter.Format(VoiceCreationDateSuite.Date, TimeZoneInfo.Local), date.Text, "Compiled date binding displays the local day");
                AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Voice_CreatedAt"), AutomationProperties.GetName(date), "Creation date has a localized accessible name");
                var idlePlay = Visuals(cardRoot).OfType<System.Windows.Shapes.Path>().Single(path => ReferenceEquals(path.Data, view.FindResource("AvatarPreviewPlayGeometry")));
                AssertEqual(Colors.White, ((SolidColorBrush)idlePlay.Fill).Color, "Filled idle Play retains opaque white contrast in both themes");
                AssertEqual(true, Visuals(cardRoot).OfType<Button>().Where(button => BindingOperations.GetBinding(button, Button.CommandProperty)?.Path.Path.EndsWith("PreviewCommand") != true).All(button => button.Focusable), "Card actions retain keyboard focus eligibility");
                AssertEqual<object?>(selected ? vm.CachedVoiceId : card, selected ? title.CommandParameter : action.CommandParameter, "Actions retain their original selection/identity parameters");
                AssertEqual(selected ? 56d : 48d, Visuals(cardRoot).OfType<System.Windows.Shapes.Ellipse>().Single(ellipse => ellipse.Width == (selected ? 56 : 48)).ActualWidth, "Portraits use the approved slightly larger list/selected allocation");
                if (proofDirectory is not null && locale == "en" && width is 320 or 640 && dpi == 1)
                    Save(cardRoot, Path.Combine(proofDirectory, $"{(selected ? "selected" : mode.ToString())}-{(dark ? "dark" : "light")}-{width}-inline-card.png"));
            }
        });

    private static void InspectDescriptions(CardFixture fixture, string? proofDirectory)
    {
        var vm = fixture.ViewModel;
        var card = fixture.Card;
        var view = fixture.View;
        var width = fixture.Width;
        var locale = fixture.Locale;
        var dark = fixture.Dark;
        var dpi = fixture.Dpi;
        var mode = fixture.Mode;
        foreach (var part in fixture.Parts())
        {
            var selected = part.Selected;
            var tag = part.Tag;
            var cardRoot = part.CardRoot;
            var line = part.Description;
            var description = (TextBlock)line.Child;
            var author = part.Author;
            var metadata = part.Metadata;
            // Runtime whitespace transitions must fold the whole description row without changing provider text.
            var original = line.Description!;
            var displayed = description.Text;
            var expandedAuthorY = author.TranslatePoint(new Point(), metadata).Y;
            var expandedTagsY = tag.TranslatePoint(new Point(), metadata).Y;
            double? foldedTagsY = null;
            foreach (var empty in new string?[] { null, "", " ", "\t\r\n " })
            {
                if (selected) vm.CachedVoiceDescription = empty;
                else card.Description = empty!;
                SettingsLayoutSuite.Layout(view, width);
                AssertEqual(Visibility.Collapsed, description.Visibility, "Null/empty/whitespace descriptions collapse in all four card locations");
                var y = author.TranslatePoint(new Point(), metadata).Y;
                AssertEqual(expandedAuthorY, y, "The inline author baseline stays fixed when description disappears");
                var tagsY = tag.TranslatePoint(new Point(), metadata).Y;
                AssertEqual(true, tagsY < expandedTagsY, "Language/footer content moves up when description disappears");
                if (foldedTagsY is { } prior) AssertEqual(prior, tagsY, "Every empty description leaves exactly the same lower-content geometry");
                foldedTagsY = tagsY;
                AssertEqual(0d, line.DesiredSize.Height, "The preview container also releases the whole row");
                AssertEqual(empty ?? "", line.Description ?? "", "Visibility decisions preserve the provider text");
                if (proofDirectory is not null && locale == "en" && width is 320 or 640 && dpi == 1 && empty == "")
                    Save(cardRoot, Path.Combine(proofDirectory, $"{(selected ? "selected" : mode.ToString())}-{(dark ? "dark" : "light")}-{width}-empty-description.png"));
            }
            if (selected) vm.CachedVoiceDescription = original;
            else card.Description = original;
            SettingsLayoutSuite.Layout(view, width);
            AssertEqual(Visibility.Visible, description.Visibility, "Nonempty description row reappears at runtime");
            AssertEqual(displayed, description.Text, "Restoring the original restores the same one-line preview");
            AssertEqual(expandedTagsY, tag.TranslatePoint(new Point(), metadata).Y, "Restoring the description restores the space before languages");
            AssertEqual(expandedAuthorY, author.TranslatePoint(new Point(), metadata).Y, "Restoring description restores the metadata position");
        }
    }

    private static void InspectDates(CardFixture fixture)
    {
        var vm = fixture.ViewModel;
        var card = fixture.Card;
        var view = fixture.View;
        var width = fixture.Width;
        foreach (var part in fixture.Parts())
        {
            var selected = part.Selected;
            var date = part.Date;
            if (selected) vm.CachedVoiceCreatedAt = null;
            else card.CreatedAt = null;
            SettingsLayoutSuite.Layout(view, width);
            AssertEqual("—", date.Text, "Absent creation date updates to an em dash at runtime");
            if (selected) vm.CachedVoiceCreatedAt = VoiceCreationDateSuite.Date;
            else card.CreatedAt = VoiceCreationDateSuite.Date;
            SettingsLayoutSuite.Layout(view, width);
            AssertEqual(VoiceCreationDateConverter.Format(VoiceCreationDateSuite.Date, TimeZoneInfo.Local), date.Text, "Restoring creation date restores the compiled local-day binding");
        }
    }

    private static void InspectVoiceTags(CardFixture fixture)
    {
        foreach (var part in fixture.Parts())
        {
            var title = part.Title;
            var name = (TextBlock)title.Content;
            var marker = (VoiceTagIcon)title.Template.FindName("VoiceTagMarker", title);
            var copy = (System.Windows.Shapes.Path)title.Template.FindName("CopyIcon", title);
            var originalId = title.CommandParameter;
            var originalName = name.Text;
            var originalWidth = name.MaxWidth;
            AssertEqual(false, IsPresented(marker), "A missing tag leaves the original header intact");
            foreach (var tag in new string?[] { "male", "female", null })
            {
                if (part.Selected) fixture.ViewModel.CachedVoiceTag = tag;
                else fixture.Card.VoiceTag = tag;
                SettingsLayoutSuite.Layout(fixture.View, fixture.Width);
                AssertEqual(originalName, name.Text, "The same name survives a metadata refresh");
                AssertEqual(originalId, title.CommandParameter, "The title still copies its own Voice ID");
                AssertEqual(tag is not null, IsPresented(marker), "Only unambiguous metadata occupies the slot");
                if (tag is null)
                {
                    AssertEqual(originalWidth, name.MaxWidth, "Removing metadata returns the full title slot");
                    AssertInlineHeader(title, part.Author, part.Actions, part.CardRoot);
                    continue;
                }

                var hint = tag == "male" ? "Tag · Male voice" : "Tag · Female voice";
                AssertEqual(hint, AutomationProperties.GetItemStatus(title), "The keyboard copy action exposes a localized tag status");
                AssertEqual(hint, marker.ToolTip, "A marker has independent hover text");
                AssertEqual(hint, AutomationProperties.GetName(marker), "The marker has an accessible label");
                AssertEqual(new Size(16, 16), marker.RenderSize, "Tag vector retains its card size at fractional DPI");
                AssertEqual(true, Math.Abs(name.MaxWidth - Math.Max(0, title.ActualWidth - 37)) < .001,
                    "The title yields space for both vectors before ellipsis");
                var left = marker.TranslatePoint(new Point(), title).X;
                AssertEqual(true, Math.Abs(left - 4 - name.MaxWidth) < .001
                    && Math.Abs(copy.TranslatePoint(new Point(), title).X - left - 21) < .001,
                    "Four DIP precede the tag and five separate it from Copy");
                AssertEqual(true, part.Action.IsHitTestVisible && title.TranslatePoint(new Point(title.ActualWidth, 0), part.CardRoot).X
                    <= part.Actions.TranslatePoint(new Point(), part.CardRoot).X + .001, "The action strip remains reserved");
                new RenderTargetBitmap(32, 32, 192, 192, PixelFormats.Pbgra32).Render(marker);
                var ink = Drawings(VisualTreeHelper.GetDrawing(marker)!).OfType<GeometryDrawing>().Single(shape => shape.Pen is not null);
                var expected = tag == "male"
                    ? (fixture.Dark ? Color.FromRgb(0x67, 0xbd, 0xff) : Color.FromRgb(0x14, 0x75, 0xd3))
                    : (fixture.Dark ? Color.FromRgb(0xff, 0x87, 0xbb) : Color.FromRgb(0xd9, 0x3b, 0x83));
                AssertEqual(expected, ((SolidColorBrush)ink.Pen!.Brush).Color, "The provider tag uses distinct theme-aware vector ink");
                var press = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                    { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent };
                marker.RaiseEvent(press);
                AssertEqual(true, press.Handled && !title.IsPressed, "Pressing the tag cannot arm the copy button");
            }
        }
    }

    private static void InspectRuntimeHeaders(CardFixture fixture)
    {
        var vm = fixture.ViewModel;
        var card = fixture.Card;
        var view = fixture.View;
        var width = fixture.Width;
        foreach (var part in fixture.Parts())
        {
            var selected = part.Selected;
            var cardRoot = part.CardRoot;
            var title = part.Title;
            var author = part.Author;
            var actions = part.Actions;
            var originalTitle = ((TextBlock)title.Content).Text;
            var originalAuthor = author.Text;
            foreach (var (name, writer) in new[] { ("Short", new string('W', 120)), (new string('W', 120), "Li"), ("漢字 e\u0301 " + new string('W', 100), "العربية עברית " + new string('W', 100)), ("Short", (string?)null), ("Short", ""), ("Short", " \t\r\n "), ("", "Only author") })
            {
                if (selected) { vm.CachedVoiceTitle = name; vm.CachedVoiceAuthor = writer; }
                else { card.Title = name; card.AuthorName = writer!; }
                SettingsLayoutSuite.Layout(view, width);
                AssertInlineHeader(title, author, actions, cardRoot);
                AssertEqual(writer ?? "", author.Text, "Inline layout preserves the original provider author string");
            }
            if (selected) { vm.CachedVoiceTitle = originalTitle; vm.CachedVoiceAuthor = originalAuthor; }
            else { card.Title = originalTitle; card.AuthorName = originalAuthor; }
            SettingsLayoutSuite.Layout(view, width);
            AssertInlineHeader(title, author, actions, cardRoot);
        }
    }

    private static void InspectInheritance(CardFixture fixture)
    {
        var view = fixture.View;
        var width = fixture.Width;
        foreach (var part in fixture.Parts())
        {
            var cardRoot = part.CardRoot;
            var title = part.Title;
            var author = part.Author;
            var actions = part.Actions;
            var group = (Panel)title.Parent;
            var actionStart = actions.TranslatePoint(new Point(), cardRoot).X;
            group.SetValue(TextElement.FontFamilyProperty, new FontFamily("Georgia"));
            group.Language = XmlLanguage.GetLanguage("ja-JP");
            author.FlowDirection = FlowDirection.RightToLeft;
            SettingsLayoutSuite.Layout(view, width);
            AssertInlineHeader(title, author, actions, cardRoot);
            AssertEqual(actionStart, actions.TranslatePoint(new Point(), cardRoot).X, "Changed inherited font/culture and author flow cannot reorder actions");
            author.ClearValue(FrameworkElement.FlowDirectionProperty);
            group.ClearValue(FrameworkElement.LanguageProperty);
            group.ClearValue(TextElement.FontFamilyProperty);
            SettingsLayoutSuite.Layout(view, width);
            AssertInlineHeader(title, author, actions, cardRoot);
        }
    }

    private static void InspectTooltips(CardFixture fixture)
    {
        var view = fixture.View;
        foreach (var part in fixture.Parts())
        {
            var date = part.Date;
            var tooltip = (ToolTip)date.ToolTip;
            tooltip.PlacementTarget = date; tooltip.IsOpen = true;
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            var tooltipText = ((StackPanel)tooltip.Content).Children.OfType<TextBlock>().ToArray();
            AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_Voice_CreatedAt"), tooltipText[0].Text, "Native date tooltip resolves its localized caption");
            AssertEqual(VoiceCreationDateConverter.Format(VoiceCreationDateSuite.Date, TimeZoneInfo.Local, true), tooltipText[1].Text, "Native date tooltip binds the complete local timestamp and offset");
            tooltip.IsOpen = false;
        }
    }

    private static void InspectLoading(CardFixture fixture)
    {
        var vm = fixture.ViewModel;
        var card = fixture.Card;
        var view = fixture.View;
        var width = fixture.Width;
        card.IsLoadingMetadata = true; card.HasMetadata = false;
        SettingsLayoutSuite.Layout(view, width);
        var apply = Visuals(view).OfType<Button>().Where(IsPresented).Single(button => ReferenceEquals(button.Command, vm.SelectVoiceCommand));
        AssertEqual(card.IsApplied, apply.IsEnabled, "A loading placeholder permits clearing only an already applied voice");
        var wasApplied = card.IsApplied; card.IsApplied = false;
        SettingsLayoutSuite.Layout(view, width);
        AssertEqual(false, apply.IsEnabled, "Unapplied loading placeholders retain disabled Apply");
        card.IsApplied = wasApplied;
        card.HasMetadata = true; card.IsLoadingMetadata = false;
    }

    private static void AssertInlineHeader(Button title, TextBlock author, StackPanel actions, Border cardRoot)
    {
        AssertEqual(true, ReferenceEquals(title.Parent, author.Parent), "Author belongs beside the dedicated title button in the same finite header group");
        var group = (Panel)title.Parent;
        var separator = group.Children.OfType<TextBlock>().Single(block => block.Text == "·");
        var name = (TextBlock)title.Content;
        AssertEqual(14d, name.FontSize, "All four card titles use the approved 14-DIP host font");
        AssertEqual(FontWeights.Medium, name.FontWeight, "Title retains medium emphasis");
        AssertEqual(11d, author.FontSize, "The inline author is 11-DIP secondary text");
        AssertEqual(author.FontSize, separator.FontSize, "The middle dot uses the same size as the author");
        AssertEqual(author.FindResource("TextFillColorSecondaryBrush"), author.Foreground, "The author keeps secondary emphasis");
        AssertEqual(separator.FindResource("TextFillColorTertiaryBrush"), separator.Foreground, "The middle dot uses quieter theme ink");
        AssertEqual(FontWeights.Normal, author.FontWeight, "The inline author retains normal weight");
        AssertEqual(new Thickness(6, 0, 6, 0), separator.Margin, "The middle dot has six-DIP side gaps");
        AssertEqual(true, group.ActualWidth > 0 && double.IsFinite(group.ActualWidth), "The text group receives a finite viewport after reserving actions");
        AssertEqual(true, group.ActualHeight >= 32, "Header retains its 32-DIP minimum row");
        var groupEnd = group.TranslatePoint(new Point(group.ActualWidth, 0), cardRoot).X;
        AssertEqual(true, groupEnd <= actions.TranslatePoint(new Point(), cardRoot).X + .001, "Finite text cannot escape into the reserved action strip");
        AssertEqual(true, name.TextTrimming == TextTrimming.CharacterEllipsis && author.TextTrimming == TextTrimming.CharacterEllipsis, "Both header strings retain single-line character ellipsis");
        AssertEqual(TextWrapping.NoWrap, name.TextWrapping, "The title never wraps");
        AssertEqual(TextWrapping.NoWrap, author.TextWrapping, "The author never wraps");
        var hasAuthor = !string.IsNullOrWhiteSpace(author.Text);
        var hasTitle = name.Visibility == Visibility.Visible && !string.IsNullOrWhiteSpace(name.Text);
        AssertEqual(hasAuthor ? Visibility.Visible : Visibility.Collapsed, author.Visibility, "Trim-empty authors collapse without modifying metadata");
        AssertEqual(hasAuthor && hasTitle ? Visibility.Visible : Visibility.Collapsed, separator.Visibility, "The dot requires both a presented title and nonempty author");
        AssertEqual(hasTitle ? Visibility.Visible : Visibility.Collapsed, title.Visibility, "An absent title cannot leave an icon or copy action beside the author");
        var titleNatural = hasTitle ? NaturalWidth(name) + 17 : 0;
        var authorNatural = hasAuthor ? NaturalWidth(author) : 0;
        var remaining = Math.Max(0, group.ActualWidth - (hasTitle && hasAuthor ? NaturalWidth(separator) + 12 : 0));
        var expectedTitleWidth = Math.Min(titleNatural, remaining - (hasTitle ? Math.Min(authorNatural, remaining * .35) : Math.Min(authorNatural, remaining)));
        AssertEqual(true, Math.Abs(title.ActualWidth - expectedTitleWidth) < .001, "The complete title and icon share one finite priority slot");
        if (hasTitle) AssertCopyIcon(title, name, expectedTitleWidth);
        if (!hasAuthor) return;
        AssertEqual(author.Text, author.ToolTip, "The full author remains available in its tooltip");
        AssertEqual(author.Text, AutomationProperties.GetName(author), "The full author remains available to automation");
        AssertEqual(true, author.ActualWidth >= 0 && double.IsFinite(author.ActualWidth), "The author has a finite arrange slot");
        var authorSlot = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(author);
        AssertEqual(true, Math.Abs(authorSlot.Width - Math.Min(authorNatural, remaining - expectedTitleWidth)) < .001, "Unused short-title width returns to the author, capped to its natural width");
        AssertEqual(true, authorSlot.Right <= group.ActualWidth + .001, "The author's finite arrange slot stays inside the reserved header viewport");
        var visibleAuthor = new Rect(author.RenderSize);
        var clip = VisualTreeHelper.GetClip(author);
        if (clip is not null) visibleAuthor.Intersect(clip.Bounds);
        AssertEqual(true, author.TransformToAncestor(group).TransformBounds(visibleAuthor).Right <= group.ActualWidth + .001,
            $"Actual author ink viewport cannot escape its slot: render={author.ActualWidth:R}, slot={authorSlot.Width:R}, clip={clip?.Bounds}");
        if (author.Text == "Li")
        {
            var dpi = VisualTreeHelper.GetDpi(author).DpiScaleX;
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(author.ActualWidth * dpi), (int)Math.Ceiling(author.ActualHeight * dpi), 96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
            bitmap.Render(author);
            var typeface = new Typeface(author.FontFamily, author.FontStyle, author.FontWeight, author.FontStretch);
            AssertEqual(true, typeface.TryGetGlyphTypeface(out var font), "The short Latin author fixture uses the resolved host typeface");
            AssertEnumerableEqual(new[] { font!.CharacterToGlyphMap['L'], font.CharacterToGlyphMap['i'] },
                Drawings(VisualTreeHelper.GetDrawing(author)!).OfType<GlyphRunDrawing>().SelectMany(drawing => drawing.GlyphRun.GlyphIndices),
                "A naturally fitting short author draws both actual letters without unexpected native ellipsis");
        }
        if (!hasTitle) return;
        AssertEqual(true, title.TranslatePoint(new Point(title.ActualWidth, 0), group).X <= separator.TranslatePoint(new Point(), group).X + .001, "Title and separator slots do not overlap");
        AssertEqual(true, separator.TranslatePoint(new Point(separator.ActualWidth, 0), group).X <= author.TransformToAncestor(group).TransformBounds(new Rect(author.RenderSize)).Left + .001, "Separator and author slots do not overlap");
        AssertEqual(true, Math.Abs(author.TransformToAncestor(group).TransformBounds(new Rect(author.RenderSize)).Left - title.TranslatePoint(new Point(title.ActualWidth, 0), group).X - separator.ActualWidth - 12) < .001, $"Header strings pack consecutively without a star-column gap: title={title.ActualWidth:R}, dot={separator.ActualWidth:R}, authorX={author.TransformToAncestor(group).TransformBounds(new Rect(author.RenderSize)).Left:R}, group={group.ActualWidth:R}");
        var baseline = name.TranslatePoint(new Point(0, Baseline(name)), group).Y;
        AssertEqual(true, Math.Abs(baseline - author.TranslatePoint(new Point(0, Baseline(author)), group).Y) < .001, "Title and smaller author share the actual measured typographic baseline");
        AssertEqual(true, Math.Abs(baseline - separator.TranslatePoint(new Point(0, Baseline(separator)), group).Y) < .001, "Middle dot shares the title baseline");
        AssertEqual<object?>(null, name.ToolTip, "Title text does not override the button's combined native copy/full-title tooltip");
        AssertEqual(name.Text, AutomationProperties.GetHelpText(name), "Ellipsized title retains complete automation text");
    }

    private static void AssertCopyIcon(Button title, TextBlock text, double slot)
    {
        var icon = (System.Windows.Shapes.Path)title.Template.FindName("CopyIcon", title);
        AssertEqual(true, title.IsEnabled && IsPresented(icon), "A valid title shows the copy icon without requiring hover");
        AssertEqual(new Thickness(0, 0, 17, 0), title.Padding, "The title reserves twelve DIP plus the five-DIP gap");
        AssertEqual(new Size(12, 12), icon.RenderSize, "Copy artwork has the same size on both card templates");
        AssertEqual(true, !icon.RenderedGeometry.Bounds.IsEmpty && icon.StrokeThickness > 0 && icon.Opacity > 0, "The copy outline is drawn");
        AssertEqual(title.FindResource("TextFillColorSecondaryBrush"), icon.Stroke, "The resting icon follows the secondary text brush");
        AssertEqual(false, icon.IsHitTestVisible || icon.Focusable, "Copy artwork cannot take input or keyboard focus");
        var iconBounds = icon.TransformToAncestor(title).TransformBounds(new Rect(icon.RenderSize));
        AssertEqual(true, Math.Abs(slot - iconBounds.Right) < .001 && Math.Abs(iconBounds.Top + iconBounds.Height / 2 - title.ActualHeight / 2) < .001,
            "The icon ends at the button edge and centers on the original text line");
        AssertEqual(true, Math.Abs(text.MaxWidth - (slot - 17)) < .001, "Only the title text yields space for the icon");

        // WPF can arrange an ellipsis wider than its allocated text viewport.
        var viewport = text.TransformToAncestor(title).TransformBounds(new Rect(text.RenderSize));
        for (Visual? current = text; current is not null && current != title; current = VisualTreeHelper.GetParent(current) as Visual)
            if (VisualTreeHelper.GetClip(current) is { } clip)
                viewport.Intersect(current.TransformToAncestor(title).TransformBounds(clip.Bounds));
        AssertEqual(true, !viewport.IsEmpty && viewport.Width > 0 && viewport.Left >= -.001 && viewport.Right <= iconBounds.Left - 5 + .001,
            "The visible title stays inside its own slot and leaves the full gap before the icon");
    }

    private static IEnumerable<Drawing> Drawings(Drawing drawing)
    {
        yield return drawing;
        if (drawing is DrawingGroup group)
            foreach (var child in group.Children)
                foreach (var descendant in Drawings(child)) yield return descendant;
    }

    private static double NaturalWidth(TextBlock text) =>
        new FormattedText(text.Text, text.Language.GetEquivalentCulture(), text.FlowDirection,
            new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch), text.FontSize,
            text.Foreground, null, TextOptions.GetTextFormattingMode(text), VisualTreeHelper.GetDpi(text).PixelsPerDip).WidthIncludingTrailingWhitespace;

    private static double Baseline(TextBlock text)
    {
        if (double.IsFinite(text.BaselineOffset)) return text.BaselineOffset;
        return new FormattedText(text.Text, text.Language.GetEquivalentCulture(), text.FlowDirection,
            new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch), text.FontSize,
            text.Foreground, VisualTreeHelper.GetDpi(text).PixelsPerDip).Baseline;
    }

    private static TextBlock BoundText(DependencyObject root, string path) => Visuals(root).OfType<TextBlock>().Single(block => BindingOperations.GetBinding(block, TextBlock.TextProperty)?.Path.Path == path);
    private static Border CardBorder(DependencyObject child)
    {
        for (var current = VisualTreeHelper.GetParent(child); current is not null; current = VisualTreeHelper.GetParent(current))
            if (current is Border { Child: DockPanel } border) return border;
        throw new InvalidOperationException("Language tags must belong to a compiled card");
    }
    private static void Save(FrameworkElement element, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth), (int)Math.Ceiling(element.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            context.DrawRectangle((Brush)element.FindResource("SolidBackgroundFillColorBaseBrush"), null, new Rect(0, 0, element.ActualWidth, element.ActualHeight));
            context.DrawRectangle(new VisualBrush(element) { Stretch = Stretch.Fill }, null, new Rect(0, 0, element.ActualWidth, element.ActualHeight));
        }
        bitmap.Render(drawing);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(path); encoder.Save(output);
    }
    private static bool IsPresented(DependencyObject element)
    {
        for (DependencyObject? current = element; current is not null; current = VisualTreeHelper.GetParent(current))
            if (current is UIElement { Visibility: not Visibility.Visible }) return false;
        return true;
    }
    private static IEnumerable<DependencyObject> Visuals(DependencyObject root)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (var descendant in Visuals(child)) yield return descendant;
        }
    }
}
