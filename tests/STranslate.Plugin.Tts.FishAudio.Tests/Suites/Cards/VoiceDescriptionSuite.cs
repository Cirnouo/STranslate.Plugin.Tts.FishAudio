using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using iNKORE.UI.WPF.Modern;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.View;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using static TestAssertions;

internal static class VoiceDescriptionSuite
{
    private const string Ellipsis = "\u2026";

    internal static async Task RunAsync(string? directory = null)
    {
        foreach (var testCase in CreateCases(directory))
            await testCase.Run();
    }

    internal static IReadOnlyList<(string Id, Func<Task> Run)> CreateCases(string? directory = null)
    {
        var cases = new List<(string Id, Func<Task> Run)>
        {
            ("cards.description/construction", () => SearchAdjustmentControlSuite.ObserveMatrixActionAsync("construction", stage =>
            {
                stage("VM construction begin");
                var vm = new SettingsViewModel(ContextProxy.CreateContext(), new Settings());
                try
                {
                    stage("compiled view/native layout begin");
                    SettingsLayoutSuite.Layout(SettingsLayoutSuite.CreateThemedView(vm));
                    stage("compiled view/native layout completed");
                }
                finally
                {
                    stage("VM cleanup begin"); vm.Dispose(); stage("VM cleanup completed");
                }
            }, prefix: "description", details: "shared-guard construction action.")),
            ("cards.description/line-boundaries", () => StaTestHost.RunOnStaThreadAsync(InspectLineBoundaries)),
        };
        foreach (var dark in new[] { false, true })
        foreach (var width in new[] { 400d, 424, 480, 640 })
        foreach (var mode in new[] { VoiceBrowseMode.Search, VoiceBrowseMode.ById, VoiceBrowseMode.Favorites })
        {
            var browse = mode switch { VoiceBrowseMode.Search => "search", VoiceBrowseMode.ById => "by-id", _ => "favorites" };
            var id = FormattableString.Invariant($"cards.description/{(dark ? "dark" : "light")}/dpi-1-25/width-{width:0}/{browse}");
            cases.Add((id, () => SearchAdjustmentControlSuite.ObserveMatrixActionAsync($"{mode}/{width}/{(dark ? "dark" : "light")}",
                stage => Inspect(width, dark, mode, directory, stage), prefix: "description",
                details: "selected/active-mode pair; full runtime sequence at actual 125% root DPI.")));
        }
        return cases;
    }

    internal static VoiceDescriptionLine BoundLine(DependencyObject root, string path) =>
        Visuals(root).OfType<VoiceDescriptionLine>().Single(line => VisualTreeHelper.GetParent(line) is UIElement { IsVisible: true }
            && BindingOperations.GetBinding(line, VoiceDescriptionLine.DescriptionProperty)?.Path.Path == path);

    internal static void AssertShortened(TextBlock preview, string original)
    {
        AssertEqual(TextWrapping.NoWrap, preview.TextWrapping, "A long description never adds a second native line");
        AssertEqual(TextTrimming.None, preview.TextTrimming, "A second trimming pass must not change the measured preview");
        AssertEqual(true, preview.Text.Length > Ellipsis.Length && preview.Text.Length < original.Length
            && preview.Text.EndsWith(Ellipsis, StringComparison.Ordinal)
            && original.StartsWith(preview.Text[..^Ellipsis.Length], StringComparison.Ordinal),
            "The long single-line sample retains a visible prefix followed by a single horizontal ellipsis");
        AssertEqual(original, AutomationProperties.GetName(preview), "A shortened preview preserves its accessible description");
    }

    private static void InspectLineBoundaries()
    {
        var preview = new TextBlock { FontFamily = new FontFamily("Segoe UI"), FontSize = 12 };
        var line = new VoiceDescriptionLine { Child = preview };
        TextOptions.SetTextFormattingMode(line, TextFormattingMode.Display);
        VisualTreeHelper.SetRootDpi(line, new DpiScale(1, 1));

        double Width(string value)
        {
            var reference = new TextBlock { Text = value, FontSize = preview.FontSize, FontFamily = preview.FontFamily };
            TextOptions.SetTextFormattingMode(reference, TextFormattingMode.Display);
            VisualTreeHelper.SetRootDpi(reference, VisualTreeHelper.GetDpi(preview));
            reference.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return reference.DesiredSize.Width;
        }

        string Show(string original, double width)
        {
            line.Description = original;
            line.Measure(new Size(width, double.PositiveInfinity));
            line.Arrange(new Rect(0, 0, width, line.DesiredSize.Height));
            line.UpdateLayout();
            AssertEqual(original, line.Description, "Measuring never rewrites the underlying description");
            return preview.Text;
        }

        const string first = "WWWWWWWW";
        var exact = Width(first);
        AssertEqual(first, Show(first, exact), "An exactly fitting single line needs no suffix");
        AssertEqual(first, Show(" \r\n\t" + first + " \r\n \t", exact), "Outer blank lines alone do not cause truncation");
        foreach (var separator in new[] { "\r", "\n", "\r\n", "\v", "\f", "\u0085", "\u2028", "\u2029" })
            AssertEqual(first + Ellipsis, Show("  " + first + "  " + separator + "  " + separator + "tail", Width(first + Ellipsis)),
                "The fitting first line signals later nonblank content across every explicit break");
        foreach (var ending in new[] { "·", "···", "…", "… ··· " })
            AssertEqual("A" + Ellipsis, Show("A" + ending + "\nB", exact), "A truncated line never doubles an existing ellipsis");
        AssertEqual(Ellipsis, Show(first, Width(Ellipsis)), "The full marker may occupy the last available space");
        AssertEqual("", Show(first, Width(Ellipsis) - 1), "A viewport narrower than the marker never shows a partial marker");
        var fittingPrefix = Enumerable.Range(0, first.Length).Last(count => Width(first[..count] + Ellipsis) <= exact);
        AssertEqual(first[..fittingPrefix] + Ellipsis, Show(first + "\ntail", exact), "A first line that fits alone makes room for the marker");
        AssertEqual("A···B", Show("A···B", exact), "Literal middle dots in a fitting description remain provider text");

        const string cluster = "e\u0301👩‍💻";
        var mixed = string.Concat(Enumerable.Repeat(cluster, 10));
        foreach (var prefix in new[] { "e\u0301", cluster, cluster + "e\u0301" })
            AssertEqual(prefix + Ellipsis, Show(mixed, Width(prefix + Ellipsis)), "A boundary retains whole accents and joined emoji");

        foreach (var scale in new[] { 1d, 1.25, 1.5 })
        {
            VisualTreeHelper.SetRootDpi(line, new DpiScale(scale, scale));
            var width = Width(first);
            AssertEqual(first, Show(first, width), "Widening restores the full line at the current DPI");
            AssertEqual("WW" + Ellipsis, Show(first, Width("WW" + Ellipsis)), "A narrower viewport recomputes the visible prefix");
            AssertEqual(first, Show(first, width), "Widening again reads the unmodified original");
            preview.FontSize = 24;
            AssertEqual(true, Show(first, width).EndsWith(Ellipsis, StringComparison.Ordinal), "Larger native glyphs force a shorter preview");
            preview.FontSize = 12;
            AssertEqual(first, Show(first, width), "Restoring the font restores the fitting text");
        }
    }

    private static void Inspect(double width, bool dark, VoiceBrowseMode mode, string? directory, Action<string> stage)
    {
        stage("VM/settings setup begin");
        // Synthetic offline text with a short first line and further paragraphs for the reported voice.
        const string id = "fb58ccc13c6e4f6a9470019d72062891";
        var settings = new Settings { VoiceId = id, CachedVoice = new() { Title = "Selected", Languages = ["ja"], SampleAudioUrl = "https://example.invalid/sample.mp3" } };
        var vm = new SettingsViewModel(ContextProxy.CreateContext(settings: settings), settings);
        try
        {
            stage("VM constructed; card/view setup begin");
            var card = new VoiceSearchItem { Id = id, Title = "Result", Languages = ["ja"], SampleAudioUrl = "https://example.invalid/sample.mp3" };
            vm.SearchResults = [card]; vm.ByIdResults = [card]; vm.FavoriteResults = [card]; vm.HasSearched = true;
            vm.BrowseMode = mode;
            var view = SettingsLayoutSuite.CreateThemedView(vm);
            view.UseLayoutRounding = true;
            view.Resources.MergedDictionaries.OfType<ThemeResources>().Single().RequestedTheme = dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
            ThemeManager.SetRequestedTheme(view, dark ? ElementTheme.Dark : ElementTheme.Light);
            stage("view/theme ready; HwndSource construction begin");
            var source = new HwndSource(new HwndSourceParameters("Offline description fixture")
            { Width = 900, Height = 1800, WindowStyle = unchecked((int)0x80000000) });
            stage("HwndSource constructed");
            try
            {
                stage("source attachment/native layout begin");
                source.RootVisual = view;
                SettingsLayoutSuite.Layout(view, width);
                stage("source native layout completed; actual DPI begin");
                typeof(VisualTreeHelper).GetMethod("SetRootDpi", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!
                    .Invoke(null, [view, new DpiScale(1.25, 1.25)]);
                stage("actual 125% DPI set");
                var multiline = new string('あ', 12) + "\r\n" + new string('い', 28) + "\r\n" + new string('う', 49);
                foreach (var (name, text) in new[] { ("one", "明るく自然な声です。"), ("three", multiline), ("long", new string('あ', 10000)), ("empty", " \r\n\t ") })
                {
                    stage($"mode={mode}; sample={name}; runtime update/native layout begin");
                    vm.BrowseMode = mode; vm.CachedVoiceDescription = text; card.Description = text;
                    SettingsLayoutSuite.Layout(view, width);
                    stage($"mode={mode}; sample={name}; native layout completed");
                    foreach (var selected in new[] { true, false })
                    {
                        stage($"mode={mode}; sample={name}; selected={selected}; description observation begin");
                        var path = selected ? nameof(vm.CachedVoiceDescription) : nameof(card.Description);
                        var line = BoundLine(view, path);
                        var description = (TextBlock)line.Child;
                        var metadata = (StackPanel)VisualTreeHelper.GetParent(line);
                        var tags = Visuals(metadata).OfType<VoiceLanguageTags>().Single();
                        var runs = description.Visibility == Visibility.Visible ? Drawings(VisualTreeHelper.GetDrawing(description)).ToArray() : [];
                        var lines = runs.Select(run => run.GlyphRun.BaselineOrigin.Y).Distinct().Order().ToArray();
                        var ink = runs.Select(run => run.GlyphRun.BuildGeometry().Bounds).Where(bounds => !bounds.IsEmpty).ToArray();
                        var bottom = ink.Length == 0 ? 0 : ink.Max(bounds => bounds.Bottom);
                        var tagTop = tags.TranslatePoint(new Point(), description).Y + 7;
                        stage($"mode={mode}; sample={name}; selected={selected}; description observation completed; lines={lines.Length}; height={description.ActualHeight:R}");
                        if (directory is not null) Console.WriteLine($"[description] mode={mode} selected={selected} case={name} dark={dark} width={width} column={description.ActualWidth:R} desired={description.DesiredSize.Height:R} actual={description.ActualHeight:R} lines={string.Join(',', lines.Select(x => x.ToString("F3")))} inkBottom={bottom:R} tagTop={tagTop:R} gap={tagTop-bottom:R}");
                        if (directory is not null && mode == VoiceBrowseMode.Search && name is "one" or "three" or "long")
                        {
                            Directory.CreateDirectory(directory);
                            var cardRoot = AvatarPreviewSuite.Card(description);
                            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(cardRoot.ActualWidth * 1.25), (int)Math.Ceiling(cardRoot.ActualHeight * 1.25), 120, 120, PixelFormats.Pbgra32);
                            var drawing = new DrawingVisual();
                            using (var context = drawing.RenderOpen())
                            {
                                context.DrawRectangle((Brush)view.FindResource("SolidBackgroundFillColorBaseBrush"), null, new Rect(cardRoot.RenderSize));
                                context.DrawRectangle(new VisualBrush(cardRoot), null, new Rect(cardRoot.RenderSize));
                            }
                            bitmap.Render(drawing);
                            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                            using var output = File.Create(Path.Combine(directory, $"{name}-{selected}-{dark}-{width}.png")); encoder.Save(output);
                        }
                        AssertEqual(text, line.Description, "Card layout preserves the complete provider description");
                        AssertEqual(name != "empty", ToolTipService.GetIsEnabled(description), "Blank descriptions do not enable a hover tooltip");
                        if (name == "empty")
                        {
                            AssertEqual(Visibility.Collapsed, description.Visibility, "Trim-empty descriptions fold completely");
                            AssertEqual(0d, line.DesiredSize.Height, "A blank description leaves no preview space");
                            continue;
                        }

                        AssertEqual(text, AutomationProperties.GetName(description), "Assistive technology receives the full original description");
                        AssertEqual(1, lines.Length, "Native glyphs occupy one line for short, multiline and long descriptions");
                        AssertEqual(description.Text, string.Concat(runs.Select(run => new string(run.GlyphRun.Characters.ToArray()))),
                            "The actual glyph runs include the complete preview, including the ellipsis when present");
                        AssertEqual(true, runs.All(run => run.GlyphRun.BaselineOrigin.X + run.GlyphRun.AdvanceWidths.Sum() <= line.ActualWidth + 1),
                            "The final glyph fits the viewport even at fractional DPI");
                        AssertEqual(true, bottom > 0 && description.ActualHeight - bottom < 8, "The allocation ends after its last native line");
                        if (name == "one") AssertEqual(text, description.Text, "A fitting single line remains unchanged");
                        if (name == "three") AssertEqual(new string('あ', 12) + Ellipsis, description.Text, "A fitting first line still signals hidden paragraphs");
                        if (name == "long") AssertShortened(description, text);

                        AssertEqual(true, description.ToolTip is ToolTip, "Every description uses a native tooltip");
                        var tooltip = (ToolTip)description.ToolTip;
                        AssertEqual(DependencyProperty.UnsetValue, description.ReadLocalValue(ToolTipService.InitialShowDelayProperty), "Descriptions inherit native host tooltip delay");
                        stage($"mode={mode}; sample={name}; selected={selected}; tooltip before open");
                        tooltip.PlacementTarget = description;
                        try
                        {
                            tooltip.IsOpen = true;
                            stage($"mode={mode}; sample={name}; selected={selected}; tooltip assigned open; original ContextIdle readiness begin");
                            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
                            stage($"mode={mode}; sample={name}; selected={selected}; tooltip original ContextIdle readiness completed");
                            AssertEqual(text, tooltip.Content, "Tooltip binds the full original description, including line breaks and hidden tails");
                            var wrapped = Visuals(tooltip).OfType<TextBlock>().Single(block => block.Text == text);
                            AssertEqual(TextWrapping.Wrap, wrapped.TextWrapping, "Native tooltip wraps the full description");
                            AssertEqual(true, double.IsFinite(wrapped.MaxWidth) && wrapped.MaxWidth > 0, "Tooltip has a finite reading width");
                            stage($"mode={mode}; sample={name}; selected={selected}; full content/wrap assertions completed; tooltip close begin");
                        }
                        finally
                        {
                            tooltip.IsOpen = false;
                            stage($"mode={mode}; sample={name}; selected={selected}; tooltip close completed");
                        }
                    }
                }
                stage("all selected/active-mode pair assertions completed");
            }
            finally
            {
                stage("source cleanup begin"); source.Dispose(); stage("source cleanup completed");
            }
        }
        finally
        {
            stage("VM cleanup begin"); vm.Dispose(); stage("VM cleanup completed");
        }
    }

    internal static IEnumerable<DependencyObject> Visuals(DependencyObject root)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index); yield return child;
            foreach (var nested in Visuals(child)) yield return nested;
        }
    }

    private static IEnumerable<GlyphRunDrawing> Drawings(Drawing? drawing)
    {
        if (drawing is GlyphRunDrawing glyph) yield return glyph;
        if (drawing is DrawingGroup group)
            foreach (var child in group.Children)
                foreach (var glyphRun in Drawings(child)) yield return glyphRun;
    }
}
