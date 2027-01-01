using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using iNKORE.UI.WPF.Modern;
using STranslate.Plugin.Tts.FishAudio.View;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using Path = System.IO.Path;

namespace FishAudioReadme;

internal static class Screenshots
{
    private static readonly FontFamily CaptureFont = new("Microsoft YaHei UI");
    private static readonly DpiScale CaptureDpi = new(1.25, 1.25);

    internal static Dictionary<string, BitmapSource> Render(string locale)
    {
        var data = new DemoVoices(locale);
        var images = new Dictionary<string, BitmapSource>();
        var chinese = locale.StartsWith("zh-", StringComparison.Ordinal);
        var light = CaptureTheme(false);
        var dark = CaptureTheme(true);
        images.Add("discover", Artwork.Discover(light, dark, narrow: false, night: false));
        images.Add("discover-narrow", Artwork.Discover(light, dark, narrow: true, night: false));
        images.Add("discover-dark", Artwork.Discover(light, dark, narrow: false, night: true));
        images.Add("discover-narrow-dark", Artwork.Discover(light, dark, narrow: true, night: true));
        return images;

        BitmapSource CaptureTheme(bool night)
        {
            var language = new ResourceDictionary
            {
                Source = new Uri(Path.Combine(AppContext.BaseDirectory, "Languages", locale.ToLowerInvariant() + ".xaml"))
            };
            using var vm = data.Create(language);
            vm.EditSearchOptions(["zh", "ja"], "score");
            var view = CreateView(vm, night, language);
            using var source = new HwndSource(new HwndSourceParameters("Fish Audio README")
            {
                PositionX = 20, PositionY = 20, Width = 630, Height = 3400, WindowStyle = unchecked((int)0x80000000)
            }) { RootVisual = view };

            // Realize the native text views before applying the capture DPI.
            Layout(view, 630);
            VisualTreeHelper.SetRootDpi(view, CaptureDpi);
            Layout(view, 630);
            var sample = vm.SearchResults[1];
            sample.IsBeingPreviewed = true;
            sample.PreviewProgress = .56;
            Layout(view, 630);
            var list = view.VoiceSearchResultsBody.Children.OfType<ItemsControl>().Single();
            var cards = vm.SearchResults.Select(item => (FrameworkElement)list.ItemContainerGenerator.ContainerFromItem(item)).ToArray();
            if (cards.Length != 6 || cards.Any(card => card is null || !HasPortrait(card)) || !HasPortrait(view.SelectedVoiceCard))
                throw new InvalidDataException();
            CheckMarker(view.SelectedVoiceCard, vm.CachedVoiceTag);
            for (var i = 0; i < cards.Length; i++) CheckMarker(cards[i], vm.SearchResults[i].VoiceTag);
            CheckSearchChips(view);
            var header = (FrameworkElement)view.VoiceSection.Children[0];
            var firstThree = Section(view, header, cards[2]);
            var suffix = night ? "-dark" : "";
            images.Add("voices" + suffix, Section(view, header, cards[^1]));
            images.Add("sample" + suffix, Preview(view, cards[1]));
            images.Add("actions" + suffix, Actions(view, vm, cards[1]));

            vm.HasSearched = false;
            vm.SearchQuery = vm.SearchResults[0].Title;
            Layout(view, Math.Max(302, Math.Ceiling(Bounds(view.FavoritesTabButton, view).Right + 6)));
            CheckSearchChips(view);
            images.Add("by-name" + suffix, Search(view));
            vm.SearchQuery = "";

            data.ShowLookup(vm);
            Layout(view, chinese ? 488 : 550);
            images.Add("by-id" + suffix, Section(view, view.SearchTabButton, view.VoiceSection));
            // Give the longer latency description the same width in every language.
            if (chinese) Layout(view, 550);
            images.Add("generation" + suffix, Section(view, (FrameworkElement)view.GenerationSection.Children[1], view.GenerationSection));

            Layout(view, chinese ? 416 : 452);
            images.Add("pace" + suffix, Section(view, (FrameworkElement)view.ProsodySection.Children[1],
                (FrameworkElement)view.ProsodySection.Children[2]));
            return firstThree;
        }
    }

    private static SettingsView CreateView(SettingsViewModel vm, bool night, ResourceDictionary language)
    {
        var view = new SettingsView { DataContext = vm, FontFamily = CaptureFont };
        view.Resources["ContentControlThemeFontFamily"] = CaptureFont;
        var dictionaries = view.Resources.MergedDictionaries;
        dictionaries.Add(new ThemeResources { RequestedTheme = night ? ApplicationTheme.Dark : ApplicationTheme.Light });
        dictionaries.Add(new iNKORE.UI.WPF.Modern.Controls.XamlControlsResources());
        dictionaries.Add(language);
        ThemeManager.SetRequestedTheme(view, night ? ElementTheme.Dark : ElementTheme.Light);
        view.SetResourceReference(Control.ForegroundProperty, "TextFillColorPrimaryBrush");
        view.SetResourceReference(Control.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        var accent = new SolidColorBrush(night ? Color.FromRgb(0x4C, 0xC2, 0xFF) : Color.FromRgb(0, 0x5F, 0xB8));
        accent.Freeze();
        foreach (var key in new[] { "AccentFillColorDefaultBrush", "AccentFillColorTertiaryBrush",
                     "AccentTextFillColorPrimaryBrush", "SliderTrackValueFill", "SliderThumbBackground" })
            view.Resources[key] = accent;
        return view;
    }

    private static void Layout(FrameworkElement view, double width)
    {
        view.Measure(new Size(width, double.PositiveInfinity));
        view.Arrange(new Rect(0, 0, width, view.DesiredSize.Height));
        view.UpdateLayout();
        view.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        view.UpdateLayout();
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T element) yield return element;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }

    private static bool HasPortrait(DependencyObject root) => Descendants<Ellipse>(root)
        .Any(e => e.IsVisible && e.Fill is ImageBrush { ImageSource: BitmapSource { PixelWidth: > 0 } });

    private static VoiceTagIcon TitleMarker(FrameworkElement card) =>
        Descendants<VoiceTagIcon>(card).Single(icon => icon.Name == "VoiceTagMarker");

    private static void CheckMarker(FrameworkElement card, string? tag)
    {
        var marker = TitleMarker(card);
        if (marker.IsVisible != (tag is not null) || marker.VoiceTag != tag)
            throw new InvalidDataException("The rendered voice marker does not match the voice metadata.");
    }

    private static Rect Bounds(FrameworkElement element, FrameworkElement owner) =>
        element.TransformToAncestor(owner).TransformBounds(new Rect(element.RenderSize));

    private static BitmapSource Section(SettingsView view, FrameworkElement start, FrameworkElement end)
    {
        var top = Math.Floor(Bounds(start, view).Top);
        var bottom = Math.Ceiling(Bounds(end, view).Bottom);
        return Artwork.Section(view, new Rect(0, top, view.ActualWidth, bottom - top), view.Background);
    }

    private static void CheckSearchChips(SettingsView view)
    {
        var filters = view.SearchChips;
        var visible = filters.Chips.Children.OfType<ContentControl>().Where(chip => chip.IsVisible)
            .Select(chip => chip.Content).OfType<SearchFilterOption>().ToArray();
        if (view.SearchAdjustments.Visibility != Visibility.Collapsed || !filters.IsVisible ||
            filters.MoreFilters.IsVisible || !visible.Select(option => option.Code).SequenceEqual(["zh", "ja"]) ||
            visible.Any(option => option.Flag is null || string.IsNullOrWhiteSpace(option.Name)))
            throw new InvalidDataException("Expected two visible Chinese and Japanese language chips with options closed.");
    }

    private static BitmapSource Search(SettingsView view)
    {
        var top = Bounds(view.SearchTabButton, view).Top;
        var bottom = Bounds(view.SearchSummary, view).Bottom;
        var crop = new Rect(0, top, view.ActualWidth, bottom - top);
        var scale = Math.Min(298 / crop.Width, 134 / crop.Height);
        var width = crop.Width * scale;
        var height = crop.Height * scale;
        var target = new Rect((318 - width) / 2, (150 - height) / 2, width, height);
        return Artwork.Detail(view.Background, dc => dc.Paint(view, crop, target));
    }

    private static BitmapSource Actions(SettingsView view, SettingsViewModel vm, FrameworkElement card)
    {
        var buttons = Descendants<Button>(card).ToArray();
        var like = Bounds(buttons.Single(b => b.Command == vm.ToggleFavoriteCommand), view);
        var apply = Bounds(buttons.Single(b => b.Command == vm.SelectVoiceCommand), view);
        var region = Rect.Union(like, apply);
        // A long localized description can extend beneath the buttons. Capture only their row.
        var surface = Descendants<Border>(card).Single(b => b.Name == "VoiceCard");
        const double scale = 318.0 / 100;
        var size = new Size(region.Width * scale, region.Height * scale);
        var target = new Rect(new Point((318 - size.Width) / 2, (150 - size.Height) / 2), size);
        var bounds = new Rect(0, 0, 318, 150);
        if (region.IsEmpty || !bounds.Contains(target)) throw new InvalidDataException();
        return Artwork.Detail(view.Background, dc =>
        {
            dc.DrawRectangle(surface.Background, null, bounds);
            dc.Paint(view, region, target);
        });
    }

    private static BitmapSource Preview(SettingsView view, FrameworkElement card)
    {
        var surface = Descendants<Border>(card).Single(b => b.Name == "VoiceCard");
        var ring = Descendants<Ellipse>(card).Single(e => e.Name == "SArc");
        var label = Descendants<TextBlock>(card).Single(t => t.Name == "CardTitleText");
        // Capture the native title and any provider marker together, excluding the copy button glyph.
        var title = Bounds(label, view);
        var marker = TitleMarker(card);
        if (marker.IsVisible) title.Union(Bounds(marker, view));
        var language = Descendants<VoiceLanguageTags>(card).Single();
        var pill = Descendants<Border>(language.InlinePanel).First(b => b.IsVisible);
        if (!ring.IsVisible || !label.IsVisible || !pill.IsVisible) throw new InvalidDataException();
        return Artwork.Detail(view.Background, dc =>
        {
            dc.DrawRectangle(surface.Background, null, new Rect(0, 0, 318, 150));
            dc.Paint(view, Bounds(ring, view), new Rect(25, 25, 100, 100));
            var scale = Math.Min(1.8, (318 - 142 - 12) / title.Width);
            dc.Paint(view, title, new Rect(142, 37, title.Width * scale, title.Height * scale));
            dc.Paint(pill, new Rect(pill.RenderSize), new Rect(142, 82, pill.ActualWidth * 1.4, pill.ActualHeight * 1.4));
        });
    }
}
