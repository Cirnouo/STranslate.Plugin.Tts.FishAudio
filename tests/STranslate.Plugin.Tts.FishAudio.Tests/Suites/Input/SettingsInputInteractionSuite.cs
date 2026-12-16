using System.Reflection;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using iNKORE.UI.WPF.Modern;
using iNKORE.UI.WPF.Modern.Controls;
using STranslate.Plugin.Tts.FishAudio.Caching;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.View;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using static ContextProxy;
using static StaTestHost;
using static TestAssertions;

internal static class SettingsInputInteractionSuite
{
    internal static async Task RunAllAsync(string? group = null)
    {
        var cases = CreateCases(group);
        if (group is "precision") SettingsStorageSuite.NumericSettingsNormalizeRangesAndGranularity();
        foreach (var testCase in cases)
            await testCase.Run();
    }

    internal static IReadOnlyList<(string Id, Func<Task> Run)> CreateCases(string? group = null)
    {
        if (group is not (null or "tabs" or "baseline" or "wheel" or "tooltip" or "precision" or "favorites" or "copy" or "fold-focus" or "zero" or "point")) throw new ArgumentException("Unknown settings input test group", nameof(group));
        var cases = new List<(string Id, Func<Task> Run)>();
        if (group is null or "point")
            foreach (var field in new[] {
                ("Speed", .5, 2d, 1.67), ("Volume", -10d, 10d, -3.21),
                ("Temperature", 0d, 1d, .83), ("TopP", .05, 1d, .82),
            })
                cases.Add(($"input.settings/native/track-point/{field.Item1.ToLowerInvariant()}", () => RunOnStaThreadAsync(() => SliderTrackClickMovesToPoint(field))));
        if (group is null or "zero")
            foreach (var culture in new[] { "en-US", "de-DE", "ru-RU", "tr-TR" })
                cases.Add(($"input.settings/native/volume-zero/{culture.ToLowerInvariant()}", () => RunOnStaThreadAsync(() => VolumeZeroIsCanonicalAcrossInputRoutes(culture))));
        if (group is null or "fold-focus")
            foreach (var dark in new[] { false, true })
            foreach (var name in new[] { "VoiceSearchResultsToggle", "FavoriteVoicesToggle" })
                cases.Add(($"input.settings/native/fold-focus/{(dark ? "dark" : "light")}/{(name == "VoiceSearchResultsToggle" ? "search-results" : "favorites")}",
                    () => RunOnStaThreadAsync(() => FoldControlsSeparateFocusFromPointerState(dark, name))));
        if (group is null or "tabs")
            foreach (var language in UiLocales.All)
            foreach (var dark in new[] { false, true })
                cases.Add(($"input.settings/native/tabs/{language}/{(dark ? "dark" : "light")}", () => RunOnStaThreadAsync(() => SelectedTabsKeepAccentThroughNativeStates(language, dark))));
        if (group is null or "baseline")
            cases.Add(("input.settings/native/by-id-text-geometry", () => RunOnStaThreadAsync(ByIdUsesUnchangedSearchTextGeometry)));
        if (group is null or "wheel")
            foreach (var property in new[] { "Speed", "Volume", "Temperature", "TopP" })
                cases.Add(($"input.settings/native/slider-wheel/{property.ToLowerInvariant()}", () => RunOnStaThreadAsync(() => WheelScrollsPageOverNumericRow(property))));
        if (group is null or "wheel" or "tooltip")
            foreach (var culture in new[] { "en-US", "de-DE", "ru-RU", "tr-TR" })
            foreach (var field in new[] { "Speed", "Volume", "Temperature", "TopP" })
                cases.Add(($"input.settings/native/native-tooltip/{culture.ToLowerInvariant()}/{field.ToLowerInvariant()}",
                    () => ObserveNativeToolTipActionAsync($"{culture}/{field}", stage => SliderDragUsesNativeValueToolTipAsync(culture, field, stage))));
        if (group is null or "wheel" or "tooltip")
            cases.Add(("input.settings/native/tooltip-drag-template-ownership", () => RunOnStaThreadAsync(DragToolTipFollowsTemplateAndUnloadAsync)));
        if (group is null or "favorites")
            cases.Add(("input.settings/native/empty-favorites", () => RunOnStaThreadAsync(EmptyFavoritesStayVisibleOutsideCollapsedResults)));
        if (group is null or "copy")
            foreach (var language in UiLocales.All)
            foreach (var width in new[] { 320d, 400d, 480d, 640d })
            foreach (var mode in new[] { VoiceBrowseMode.Search, VoiceBrowseMode.ById, VoiceBrowseMode.Favorites })
            {
                var browse = mode switch { VoiceBrowseMode.Search => "search", VoiceBrowseMode.ById => "by-id", _ => "favorites" };
                var id = FormattableString.Invariant($"input.settings/native/copy/{language}/width-{width:0}/{browse}");
                cases.Add((id, () => RunOnStaThreadAsync(() => VoiceTitlesExposeCopyOnlyActions(language, width, mode))));
            }
        return cases;
    }

    // Disabling native move-to-point on any compiled slider must leave its
    // actual routed track press unable to update the bound setting as expected.
    private static void SliderTrackClickMovesToPoint((string Property, double Minimum, double Maximum, double Requested) field)
    {
        var settings = new Settings { SelectedModel = "s2-pro" };
        var context = CreateContext(settings: settings);
        var storage = (ContextProxy)(object)context;
        using var vm = new SettingsViewModel(context, settings);
        var view = CreateView(vm);
        using var source = new HwndSource(new HwndSourceParameters("Fish Audio native point-click fixture") { Width = 600, Height = 2000, WindowStyle = 0, PositionX = -10000, PositionY = -10000 });
        source.RootVisual = view;
        Layout(view, 600);
        var (property, minimum, maximum, requested) = field;
        var (slider, display) = NumericDisplaySuite.Controls(view, property);
        var track = (Track)slider.Template.FindName("PART_Track", slider);
        var saves = storage.SaveCount;
        var x = track.Thumb.ActualWidth / 2 + (requested - minimum) / (maximum - minimum) * (track.ActualWidth - track.Thumb.ActualWidth);
        var press = TrackPress(source, track, new Point(x, track.ActualHeight / 2), requested > slider.Value ? track.IncreaseRepeatButton : track.DecreaseRepeatButton);
        // WPF converts the cached position through integer screen pixels.
        // Snap the actual native point to the contract's .01 ticks rather
        // than assuming that an arbitrary requested hundredth is reachable.
        var expected = Math.Clamp(Math.Round(minimum + Math.Round((press.PointValue - minimum) / .01, MidpointRounding.AwayFromZero) * .01, 2), minimum, maximum);
        AssertEqual(true, press.Args.Handled, $"{property} must consume a native point-click before repeat-button paging");
        AssertEqual(true, Math.Abs(expected - slider.Value) < 1e-9, $"{property} must move to the clicked hundredth in one press");
        AssertEqual(expected, Math.Round((double)typeof(Settings).GetProperty(property)!.GetValue(settings)!, 2), $"{property} point-click must reach its bound persisted setting");
        AssertEqual(saves + 1, storage.SaveCount, $"{property} point-click must save exactly once");
        AssertEqual(expected.ToString("F2"), display.Text, $"{property} label must follow the clicked hundredth");
        Layout(view, 600);
        foreach (var (pointX, bound, target) in new[] {
            (0d, minimum, track.DecreaseRepeatButton),
            (track.ActualWidth, maximum, track.IncreaseRepeatButton),
        })
        {
            saves = storage.SaveCount;
            TrackPress(source, track, new Point(pointX, track.ActualHeight / 2), target);
            AssertEqual(bound, slider.Value, $"{property} endpoint click must respect its existing bounds");
            AssertEqual(bound.ToString("F2"), display.Text, $"{property} displays its full endpoint");
            AssertEqual(saves + 1, storage.SaveCount, $"{property} changed endpoint must save once");
            Layout(view, 600);
            TrackPress(source, track, new Point(pointX, track.ActualHeight / 2), target);
            AssertEqual(saves + 1, storage.SaveCount, $"{property} unchanged endpoint must not save redundantly");
        }
    }

    private static (MouseButtonEventArgs Args, double PointValue) TrackPress(HwndSource source, Track track, Point point, UIElement target)
    {
        // Model WPF's cached native input position on the shared STA, restoring
        // it immediately. No OS cursor movement or installed-host claim.
        var mouse = Mouse.PrimaryDevice;
        var inputSource = typeof(MouseDevice).GetField("_inputSource", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var lastPosition = typeof(MouseDevice).GetField("_lastPosition", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var previousSource = inputSource.GetValue(mouse);
        var previousPosition = lastPosition.GetValue(mouse);
        try
        {
            inputSource.SetValue(mouse, source);
            var rootPoint = track.TranslatePoint(point, (UIElement)source.RootVisual);
            lastPosition.SetValue(mouse, source.CompositionTarget.TransformToDevice.Transform(rootPoint));
            var args = new MouseButtonEventArgs(mouse, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent };
            var pointValue = track.ValueFromPoint(mouse.GetPosition(track));
            target.RaiseEvent(args);
            return (args, pointValue);
        }
        finally
        {
            inputSource.SetValue(mouse, previousSource);
            lastPosition.SetValue(mouse, previousPosition);
        }
    }

    private static void VolumeZeroIsCanonicalAcrossInputRoutes(string culture)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            var settings = new Settings { SelectedModel = "s2-pro", Volume = -.01, Temperature = .3, TopP = .05 };
            var context = CreateContext(settings: settings);
            var storage = (ContextProxy)(object)context;
            string? saved = null;
            storage.SaveSettings = value => saved = JsonSerializer.Serialize(value);
            using var vm = new SettingsViewModel(context, settings);
            var view = CreateView(vm);
            using var source = new HwndSource(new HwndSourceParameters("Fish Audio canonical volume zero fixture") { Width = 600, Height = 800, WindowStyle = 0, PositionX = -10000, PositionY = -10000 });
            source.RootVisual = view;
            var (slider, display) = NumericDisplaySuite.Controls(view, "Volume");
            var expected = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator == "," ? "0,00" : "0.00";
            var failures = new List<string>();
            AssertEqual(.3, Logical(view).OfType<Slider>().Single(item => BindingOperations.GetBinding(item, Slider.ValueProperty)?.Path.Path == "Temperature").Value, "Precision initialization must preserve a valid fractional bound value");
            AssertEqual(.05, Logical(view).OfType<Slider>().Single(item => BindingOperations.GetBinding(item, Slider.ValueProperty)?.Path.Path == "TopP").Value, "Zero canonicalization must preserve the positive TopP floor during construction");
            void CheckZero(string route, ToolTip? toolTip = null)
            {
                var values = new[] { slider.Value, vm.Volume, settings.Volume };
                var bits = string.Join(", ", values.Select(value => $"{value:R}/0x{BitConverter.DoubleToInt64Bits(value):X16}"));
                if (values.Any(value => BitConverter.DoubleToInt64Bits(value) != 0)
                    || !Equals(expected, display.Text)
                    || (toolTip is not null && !Equals(expected, toolTip.Content)))
                    failures.Add($"{route}: slider/VM/settings {bits}; label={display.Text}; bubble={toolTip?.Content}");
            }
            foreach (var width in new[] { 400d, 600d })
            foreach (var initial in new[] { -.01, .01 })
            {
                Layout(view, width);
                var track = (Track)slider.Template.FindName("PART_Track", slider);
                slider.SetCurrentValue(Slider.ValueProperty, initial);
                var saves = storage.SaveCount;
                var command = initial < 0 ? Slider.IncreaseSmall : Slider.DecreaseSmall;
                command.Execute(null, slider);
                CheckZero($"{width}/keyboard from {initial}");
                AssertEqual(saves + 1, storage.SaveCount, "Crossing to zero must save exactly once");
                track.Thumb.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
                track.Thumb.RaiseEvent(new DragDeltaEventArgs(0, 0) { RoutedEvent = Thumb.DragDeltaEvent });
                CheckZero($"{width}/drag over the reached zero from {initial}", (ToolTip)track.Thumb.ToolTip);
                track.Thumb.RaiseEvent(new DragCompletedEventArgs(0, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
                var loaded = JsonSerializer.Deserialize<Settings>(saved!)!;
                SettingsStore.Load(CreateContext(settings: loaded), new DateTimeOffset(2026, 10, 23, 0, 0, 0, TimeSpan.Zero));
                if (BitConverter.DoubleToInt64Bits(loaded.Volume) != 0) failures.Add("Keyboard zero must survive canonical save/reload");
                slider.SetCurrentValue(Slider.ValueProperty, initial);
                Layout(view, width);
                saves = storage.SaveCount;
                var distance = -initial / (slider.Maximum - slider.Minimum) * (track.ActualWidth - track.Thumb.ActualWidth);
                track.Thumb.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
                track.Thumb.RaiseEvent(new DragDeltaEventArgs(distance, 0) { RoutedEvent = Thumb.DragDeltaEvent });
                CheckZero($"{width}/native drag from {initial}", (ToolTip)track.Thumb.ToolTip);
                AssertEqual(saves + 1, storage.SaveCount, "A native drag to zero must persist one effective value");
                track.Thumb.RaiseEvent(new DragCompletedEventArgs(0, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
            }
            foreach (var initial in new[] { -.01, .01 })
            foreach (var target in new[] { -.001, .001, -1e-16, 1e-16 })
            {
                slider.SetCurrentValue(Slider.ValueProperty, initial);
                Layout(view, 600);
                var track = (Track)slider.Template.FindName("PART_Track", slider);
                var distance = (target - initial) / (slider.Maximum - slider.Minimum) * (track.ActualWidth - track.Thumb.ActualWidth);
                track.Thumb.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
                track.Thumb.RaiseEvent(new DragDeltaEventArgs(distance, 0) { RoutedEvent = Thumb.DragDeltaEvent });
                CheckZero($"native zero-tick bucket from {initial} toward {target}", (ToolTip)track.Thumb.ToolTip);
                track.Thumb.RaiseEvent(new DragCompletedEventArgs(0, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
            }
            foreach (var stored in new[] { BitConverter.Int64BitsToDouble(long.MinValue), -.004, .004 })
            {
                var reloadSettings = new Settings { SelectedModel = "s2-pro", Volume = stored };
                var reloadContext = CreateContext(settings: reloadSettings);
                var reloadStorage = (ContextProxy)(object)reloadContext;
                string? canonical = null;
                reloadStorage.SaveSettings = value => canonical = JsonSerializer.Serialize(value);
                SettingsStore.Load(reloadContext, new DateTimeOffset(2026, 10, 23, 0, 0, 0, TimeSpan.Zero));
                if (BitConverter.DoubleToInt64Bits(reloadSettings.Volume) != 0 || reloadStorage.SaveCount != 1)
                    failures.Add($"stored {stored:R}/0x{BitConverter.DoubleToInt64Bits(stored):X16}: loaded {reloadSettings.Volume:R}/0x{BitConverter.DoubleToInt64Bits(reloadSettings.Volume):X16}, saves {reloadStorage.SaveCount}; must repair and persist canonical zero once");
                if (canonical is not null && BitConverter.DoubleToInt64Bits(JsonSerializer.Deserialize<Settings>(canonical)!.Volume) != 0)
                    failures.Add("Canonical stored zero must retain its positive sign after JSON round trip");
                SettingsStore.Load(reloadContext, new DateTimeOffset(2026, 10, 23, 0, 0, 0, TimeSpan.Zero));
                if (reloadStorage.SaveCount != 1) failures.Add("Canonical zero reload must be idempotent");
            }
            slider.SetCurrentValue(Slider.ValueProperty, -.01);
            var notifications = new List<string>();
            vm.PropertyChanging += (_, args) => { if (args.PropertyName == nameof(vm.Volume)) notifications.Add("changing"); };
            vm.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(vm.Volume)) notifications.Add("changed"); };
            var residueSaves = storage.SaveCount;
            slider.SetCurrentValue(Slider.ValueProperty, -1e-16);
            CheckZero("A raw negative floating-point residue at the zero tick");
            AssertEqual("changing,changed", string.Join(",", notifications), "Canonical source publication must retain the normal changing-before-changed notification order");
            AssertEqual(residueSaves + 1, storage.SaveCount, "A raw zero-tick residue must publish and persist only one canonical value");
            var zeroSaves = storage.SaveCount;
            notifications.Clear();
            vm.Volume = BitConverter.Int64BitsToDouble(long.MinValue);
            CheckZero("An equal signed-zero ViewModel write");
            AssertEqual(0, notifications.Count, "A signed-zero source no-op must not raise duplicate notifications");
            var zeroTrack = (Track)slider.Template.FindName("PART_Track", slider);
            zeroTrack.Thumb.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
            CheckZero("Native drag after a signed-zero source write", (ToolTip)zeroTrack.Thumb.ToolTip);
            zeroTrack.Thumb.RaiseEvent(new DragCompletedEventArgs(0, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
            AssertEqual(zeroSaves, storage.SaveCount, "Canonicalizing an already-zero value must not introduce a redundant save");
            vm.Volume = -.005;
            AssertEqual(-.005, vm.Volume, "The negative rounding midpoint must not be classified as zero");
            AssertEqual(CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator == "," ? "-0,01" : "-0.01", display.Text, "The existing midpoint-away-from-zero display rule must remain intact");
            vm.Volume = 0d;
            slider.Minimum = .05;
            AssertEqual(.05, slider.Value, "Derived value coercion must retain native dynamic minimum clamping");
            slider.SetCurrentValue(Slider.ValueProperty, -.01);
            AssertEqual(.05, slider.Value, "A raw value below a dynamic minimum must remain clamped");
            slider.Maximum = .3;
            slider.SetCurrentValue(Slider.ValueProperty, 1d);
            AssertEqual(.3, slider.Value, "Derived value coercion must retain native dynamic maximum clamping");
            slider.Minimum = -10;
            slider.Maximum = 10;
            slider.SetCurrentValue(Slider.ValueProperty, -.02);
            var negativeTrack = (Track)slider.Template.FindName("PART_Track", slider);
            Slider.IncreaseSmall.Execute(null, slider);
            AssertEqual(true, Math.Abs(-.01 - slider.Value) < 1e-9, "A real negative hundredth must remain negative");
            AssertEqual(CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator == "," ? "-0,01" : "-0.01", display.Text, "Canonical zero must not erase real negative values");
            negativeTrack.Thumb.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
            AssertEqual(display.Text, ((ToolTip)negativeTrack.Thumb.ToolTip).Content, "Native bubble and label must retain matching negative hundredths");
            negativeTrack.Thumb.RaiseEvent(new DragCompletedEventArgs(0, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
            AssertEqual("", string.Join(Environment.NewLine, failures), "All zero-producing routes must publish positive zero with identical text");
        }
        finally { CultureInfo.CurrentCulture = previousCulture; }
    }

    private static SettingsView CreateView(SettingsViewModel vm)
    {
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        Layout(view, 600);
        return view;
    }

    private static void FoldControlsSeparateFocusFromPointerState(bool dark, string name)
    {
        var settings = new Settings();
        using var vm = new SettingsViewModel(CreateContext(settings: settings), settings);
        vm.HasSearched = true;
        vm.FavoriteCount = 1;
        var view = CreateView(vm);
        view.Resources["AccentFillColorDefaultBrush"] = new SolidColorBrush(Color.FromRgb(0x00, 0x67, 0xC0));
        view.Resources.MergedDictionaries.OfType<ThemeResources>().Single().RequestedTheme = dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        ThemeManager.SetRequestedTheme(view, dark ? ElementTheme.Dark : ElementTheme.Light);
        foreach (var width in new[] { 400d, 600d })
        {
            vm.BrowseMode = name == "VoiceSearchResultsToggle" ? VoiceBrowseMode.Search : VoiceBrowseMode.Favorites;
            var toggle = (ToggleButton)view.FindName(name);
            Layout(view, width);
            var border = (Border)toggle.Template.FindName("ToggleBorder", toggle);
            var size = toggle.RenderSize;
            var padding = border.Padding;
            AssertEqual(true, toggle.Focusable && KeyboardNavigation.GetIsTabStop(toggle), "Fold controls must remain reachable by keyboard");
            AssertNotNull(toggle.FocusVisualStyle, "Fold controls must retain a keyboard navigation focus adorner");
            var focus = new Control { Style = toggle.FocusVisualStyle, Width = 32, Height = 28, Resources = view.Resources };
            Layout(focus, 32);
            var bitmap = new RenderTargetBitmap(32, 28, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(focus);
            var pixels = new byte[32 * 28 * 4];
            bitmap.CopyPixels(pixels, 32 * 4, 0);
            var visibleFocusInk = Enumerable.Range(0, 32 * 28).Any(index =>
                pixels[index * 4 + 3] > 128 && (dark
                    ? pixels[index * 4] + pixels[index * 4 + 1] + pixels[index * 4 + 2] > 384
                    : pixels[index * 4] + pixels[index * 4 + 1] + pixels[index * 4 + 2] < 384));
            AssertEqual(true, visibleFocusInk, "The keyboard focus adorner must render a contrasting outline in both themes");
            // A mouse click also grants IsKeyboardFocused. Reproduce that native
            // state without stealing OS focus or driving a user's desktop.
            SetNativeState(toggle, "IsKeyboardFocusedPropertyKey", true, typeof(UIElement));
            foreach (var expanded in new[] { false, true })
            {
                toggle.IsChecked = expanded;
                foreach (var (over, pressed, resource) in new[]
                {
                    (true, false, "SubtleFillColorSecondaryBrush"),
                    (true, true, "SubtleFillColorTertiaryBrush"),
                    (false, false, ""),
                })
                {
                    SetNativeState(toggle, "IsMouseOverPropertyKey", over, typeof(UIElement));
                    SetNativeState(toggle, "IsPressedPropertyKey", pressed, typeof(ButtonBase));
                    Layout(view, width);
                    AssertEqual(0, RenderFill(border.BorderBrush).A, "Mouse-acquired focus must not leave an accent border after the pointer moves away");
                    if (resource.Length > 0)
                        AssertEqual(view.FindResource(resource), border.Background, "Fold hover and pressed feedback must retain their theme brush");
                    else
                        AssertEqual(0, RenderFill(border.Background).A, "A focused fold control must return to its resting surface");
                    AssertEqual(size, toggle.RenderSize, "Focus and pointer states must not resize fold controls");
                    AssertEqual(padding, border.Padding, "Focus and pointer states must not move fold content");
                    AssertEqual(toggle.ToolTip, AutomationProperties.GetName(toggle), "Expanded and collapsed names must match their localized tooltip");
                }
            }
            SetNativeState(toggle, "IsKeyboardFocusedPropertyKey", false, typeof(UIElement));
        }
    }

    private static void SelectedTabsKeepAccentThroughNativeStates(string language, bool dark)
    {
        var settings = new Settings();
        using var vm = new SettingsViewModel(CreateContext(settings: settings), settings);
        var view = CreateView(vm);
        view.Resources.MergedDictionaries.OfType<ThemeResources>().Single().RequestedTheme = dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        ThemeManager.SetRequestedTheme(view, dark ? ElementTheme.Dark : ElementTheme.Light);
        view.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(FindRepoFile($"STranslate.Plugin.Tts.FishAudio/Languages/{language}.xaml"), UriKind.Absolute) });
        // A concrete accent palette avoids relying on OS accent initialization
        // in an unhosted fixture, while all text/overlay brushes remain native.
        var accent = Color.FromRgb(0x38, 0x6C, 0x9C);
        view.Resources["AccentFillColorTertiaryBrush"] = new SolidColorBrush(accent);
        var commands = new[] { vm.SwitchToSearchCommand, vm.SwitchToByIdCommand, vm.SwitchToFavoritesCommand };
        var tabs = commands.Select(command => Logical(view).OfType<Button>().Single(button => ReferenceEquals(button.Command, command))).ToArray();
        foreach (var tab in tabs)
        {
            // The host installs its native resources before constructing the
            // plugin view. Rebase the compiled inline style onto that installed
            // style here, since this shared STA intentionally has no Application.
            var installed = new Style(typeof(Button), (Style)view.FindResource(typeof(Button)));
            foreach (var setter in tab.Style.Setters) installed.Setters.Add(setter);
            foreach (var trigger in tab.Style.Triggers) installed.Triggers.Add(trigger);
            tab.Style = installed;
        }
        foreach (var width in new[] { 400d, 600d })
        {
            Layout(view, width);
            var positions = tabs.Select(tab => tab.TranslatePoint(new Point(), view).X).ToArray();
            foreach (var command in commands)
            {
                command.Execute(null);
                Layout(view, width);
                var tab = tabs[Array.IndexOf(commands, command)];
                var nativeTemplate = tab.Template;
                var foreground = (Brush)view.FindResource("TextOnAccentFillColorPrimaryBrush");
                var overlay = (SolidColorBrush)view.FindResource("TextFillColorPrimaryBrush");
                foreach (var (over, pressed, amount) in new[] { (false, false, 0d), (true, false, .08), (true, true, .16) })
                {
                    SetNativeState(tab, "IsMouseOverPropertyKey", over, typeof(UIElement));
                    SetNativeState(tab, "IsPressedPropertyKey", pressed, typeof(ButtonBase));
                    Layout(view, width);
                    var surface = Visuals(tab).OfType<FrameworkElement>().Single(element => element.Name == "Background");
                    var actual = RenderFill((Brush)surface.GetValue(Panel.BackgroundProperty));
                    var expected = Blend(accent, overlay.Color, amount);
                    NearColor(expected, actual, $"{language}/{dark}/{width}px native selected hover/press must retain the accent with the requested overlay");
                    foreach (var text in ((StackPanel)tab.Content).Children.OfType<TextBlock>())
                        AssertEqual(foreground, text.Foreground, "Both selected icon and title must retain the paired on-accent foreground through hover/press");
                    AssertEqual(nativeTemplate, tab.Template, "Native interaction and focus templates must remain installed");
                    for (var index = 0; index < tabs.Length; index++)
                        Near(positions[index], tabs[index].TranslatePoint(new Point(), view).X, "Hover/press/selection must not move peer tabs");
                }
                SetNativeState(tab, "IsPressedPropertyKey", false, typeof(ButtonBase));
                SetNativeState(tab, "IsMouseOverPropertyKey", false, typeof(UIElement));
                SetNativeState(tab, "IsKeyboardFocusedPropertyKey", true, typeof(UIElement));
                Layout(view, width);
                AssertEqual(nativeTemplate, tab.Template, "Keyboard focus must preserve the native template and focus visual");
                AssertNotNull(tab.FocusVisualStyle, "Navigation buttons must preserve their native keyboard focus indicator");
                SetNativeState(tab, "IsKeyboardFocusedPropertyKey", false, typeof(UIElement));
            }
        }
    }

    private static void ByIdUsesUnchangedSearchTextGeometry()
    {
        var settings = new Settings();
        using var vm = new SettingsViewModel(CreateContext(settings: settings), settings);
        var view = CreateView(vm);
        var search = BoundInput(view, "SearchQuery");
        var byId = BoundInput(view, "VoiceIdInput");
        foreach (var width in new[] { 400d, 600d })
        {
            vm.SearchQuery = "0123456789abcdef";
            vm.VoiceIdInput = "0123456789abcdef";
            vm.BrowseMode = VoiceBrowseMode.Search;
            Layout(view, width);
            AssertEqual(new Thickness(10, 5, 68, 6), search.Padding, "Search retains native text insets and reserves its embedded Clear and Adjust actions");
            AssertEqual(VerticalAlignment.Top, search.VerticalContentAlignment, "Search vertical placement must remain unchanged");
            AssertEqual(14d, search.FontSize, "Search must keep native text metrics");
            var searchCaret = search.GetRectFromCharacterIndex(0);
            var searchTop = search.TranslatePoint(new Point(0, searchCaret.Top), view).Y;
            var searchViewport = Visuals(search).OfType<ScrollContentPresenter>().Single();
            var viewportHeight = searchViewport.ActualHeight;
            vm.BrowseMode = VoiceBrowseMode.ById;
            Layout(view, width);
            AssertEqual(search.Padding.Top, byId.Padding.Top, "Only By ID must adopt the existing Search top padding");
            AssertEqual(search.Padding.Bottom, byId.Padding.Bottom, "Only By ID must adopt the existing Search bottom padding");
            AssertEqual(68d, byId.Padding.Right, "By ID must reserve its embedded Clear and Paste actions");
            AssertEqual(search.FontFamily, byId.FontFamily, "Both query inputs must use the existing native font");
            AssertEqual(search.FontSize, byId.FontSize, "Both query inputs must use the existing native font size");
            var idCaret = byId.GetRectFromCharacterIndex(0);
            Near(searchTop, byId.TranslatePoint(new Point(0, idCaret.Top), view).Y, "The actual typed text must start at the existing Search baseline");
            Near(searchCaret.Height, idCaret.Height, "The actual typed text must retain the same native line height");
            Near(viewportHeight, Visuals(byId).OfType<ScrollContentPresenter>().Single().ActualHeight, "The native text viewport heights must match");
            vm.SearchQuery = "";
            vm.VoiceIdInput = "";
            foreach (var mode in new[] { VoiceBrowseMode.Search, VoiceBrowseMode.ById }) { vm.BrowseMode = mode; Layout(view, width); }
            var searchPlaceholder = Visuals(search).OfType<TextBlock>().Single(block => block.Name == "PlaceholderTextContentPresenter");
            var idPlaceholder = Visuals(byId).OfType<TextBlock>().Single(block => block.Name == "PlaceholderTextContentPresenter");
            Near(searchPlaceholder.Padding.Top, idPlaceholder.Padding.Top, "Placeholder top placement must match the unchanged Search field");
            Near(searchPlaceholder.Padding.Bottom, idPlaceholder.Padding.Bottom, "Placeholder bottom placement must match the unchanged Search field");
        }
    }

    private static void WheelScrollsPageOverNumericRow(string property)
    {
        var settings = new Settings { SelectedModel = "s2-pro" };
        var context = CreateContext(settings: settings);
        var storage = (ContextProxy)(object)context;
        using var vm = new SettingsViewModel(context, settings);
        var view = CreateView(vm);
        var page = new ScrollViewer { Content = view, Height = 180, CanContentScroll = false };
        var (slider, display) = NumericDisplaySuite.Controls(view, property);
        var initial = slider.Value;
        var saves = storage.SaveCount;
        var bubbles = 0;
        view.MouseWheel += (_, _) => bubbles++;
        foreach (var width in new[] { 400d, 600d })
        {
            Layout(page, width);
            var track = (Track)slider.Template.FindName("PART_Track", slider);
            var original = track.Thumb.ToolTip;
            UIElement[] targets = [display, slider, track, Visuals(track.Thumb).OfType<UIElement>().Last(),
                Visuals(track.DecreaseRepeatButton).OfType<UIElement>().Last(), Visuals(track.IncreaseRepeatButton).OfType<UIElement>().Last()];
            foreach (var target in targets)
            {
                target.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
                foreach (var delta in new[] { -120, -60, -60, 120, 240 })
                {
                    page.ScrollToVerticalOffset(page.ScrollableHeight / 2);
                    page.UpdateLayout();
                    var offset = page.VerticalOffset;
                    var before = bubbles;
                    Wheel(target, delta);
                    page.UpdateLayout();
                    AssertEqual(before + 1, bubbles, $"{property} wheel reaches the page exactly once");
                    AssertEqual(true, delta < 0 ? page.VerticalOffset > offset : page.VerticalOffset < offset,
                        $"{property} full and partial wheel gestures scroll the surrounding ScrollViewer");
                    AssertEqual(initial, slider.Value, $"{property} wheel preserves the slider value");
                    AssertEqual(initial.ToString("F2"), display.Text, $"{property} wheel preserves the label");
                    AssertEqual(original, track.Thumb.ToolTip, $"{property} wheel never replaces the thumb tooltip");
                    AssertEqual(saves, storage.SaveCount, $"{property} wheel cannot save");
                }
                target.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseLeaveEvent });
            }
        }
    }

    internal static async Task NativeToolTipDiagnosticsPreserveFailuresWithoutRetryAsync()
    {
        // These contracts catch replacement/retry, lost failure identity and
        // unbounded observation without dispatching WPF or waiting on real time.
        var outer = new RegressionExecutionTimeoutException();
        Func<Task>? queued = null;
        var dispatches = 0;
        var runs = 0;
        var observations = 0;
        Exception? caught = null;
        var output = new List<string>();
        TimeSpan? executionBudget = null;
        try
        {
            await ObserveNativeToolTipActionAsync("queued-contract", stage => { runs++; stage("original action body"); return Task.CompletedTask; },
                dispatch: (callback, timeout) => { executionBudget = timeout; dispatches++; queued = callback; throw outer; },
                observe: async completion => { observations++; await queued!(); await completion; }, write: output.Add);
        }
        catch (Exception error) { caught = error; }
        AssertEqual(true, ReferenceEquals(outer, caught), "Queued observation must preserve the original outer timeout identity");
        AssertEqual(1, observations, "A queued outer deadline must observe its same action exactly once");
        AssertEqual(1, dispatches, "Observation must not dispatch a replacement action");
        AssertEqual(1, runs, "The original queued action must run once without retry");
        AssertEqual(true, output.Any(line => line.Contains("before entry", StringComparison.Ordinal)), "Queued failure must identify its pre-entry phase");
        AssertEqual(true, output.Any(line => line.Contains("original action body", StringComparison.Ordinal)), "Failure output must retain the action phases");
        AssertEqual<TimeSpan?>(TimeSpan.FromSeconds(120), executionBudget, "Numeric tooltip injected dispatch receives the shared execution guard");
        AssertEqual(true, output.Any(line => line.Contains("queued with shared 120s async action deadline", StringComparison.Ordinal)), "Numeric tooltip diagnostics describe the actual injected guard");

        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? originalAction = null;
        dispatches = 0; runs = 0; observations = 0; caught = null; output.Clear();
        try
        {
            await ObserveNativeToolTipActionAsync("entered-contract", async stage => { runs++; stage("entered action waiting"); await release.Task; stage("same action resumed"); },
                dispatch: (callback, _) => { dispatches++; originalAction = callback(); throw outer; },
                observe: async completion => { observations++; AssertEqual(false, completion.IsCompleted, "Observation must see the incomplete entered action"); release.SetResult(); await completion; }, write: output.Add);
        }
        catch (Exception error) { caught = error; }
        await originalAction!.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(true, ReferenceEquals(outer, caught), "Late entered-action completion must leave the original deadline failed");
        AssertEqual(1, dispatches, "Entered observation must not dispatch again");
        AssertEqual(1, runs, "The entered action must not be replaced or retried");
        AssertEqual(1, observations, "The entered action gets one observation");
        AssertEqual(true, output.Any(line => line.Contains("after entry", StringComparison.Ordinal)), "Entered failure must identify its execution phase");
        AssertEqual(true, output.Any(line => line.Contains("same action resumed", StringComparison.Ordinal)), "Failure phases must include the same action's late completion");

        foreach (var inner in new Exception[] { new TimeoutException("Synthetic action-owned timeout"), new InvalidOperationException("Synthetic action failure") })
        {
            runs = 0; observations = 0; caught = null; output.Clear();
            try
            {
                await ObserveNativeToolTipActionAsync("inner-contract", _ => { runs++; throw inner; },
                    dispatch: (callback, _) => callback(), observe: _ => { observations++; return Task.CompletedTask; }, write: output.Add);
            }
            catch (Exception error) { caught = error; }
            AssertEqual(true, ReferenceEquals(inner, caught), "An action-owned failure must preserve its exact exception identity");
            AssertEqual(0, observations, "An action-owned TimeoutException must not be treated as the outer deadline");
            AssertEqual(1, runs, "An action-owned failure must never retry");
            AssertEqual(true, output.Any(line => line.Contains("action failed", StringComparison.Ordinal)), "An action-owned failure must dump its phase evidence");
        }

        runs = 0; observations = 0; caught = null; output.Clear();
        try
        {
            await ObserveNativeToolTipActionAsync("observation-failure-contract", _ => { runs++; return Task.CompletedTask; },
                dispatch: (callback, _) => { queued = callback; throw outer; },
                observe: _ => { observations++; throw new IOException("Synthetic observation failure"); }, write: output.Add);
        }
        catch (Exception error) { caught = error; }
        AssertEqual(true, ReferenceEquals(outer, caught), "Observation failure must not replace the original outer exception");
        AssertEqual(1, observations, "Observation failure must not trigger a second observer");
        AssertEqual(0, runs, "Observation failure must not execute replacement work");
        AssertEqual(true, output.Any(line => line.Contains("observation ended (IOException)", StringComparison.Ordinal)), "The observation failure must remain visible in safe diagnostics");
        await queued!();
        AssertEqual(1, runs, "The original queued action can still complete once after observation fails");

        var exactClock = new ManualStreamingTimeProvider();
        var incomplete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var exactBound = BoundNativeToolTipObservation(incomplete.Task, exactClock);
        exactClock.Advance(TimeSpan.FromMilliseconds(9999));
        AssertEqual(false, exactBound.IsCompleted, "The actual observation helper must remain pending at 9999ms");
        exactClock.Advance(TimeSpan.FromMilliseconds(1));
        AssertEqual(true, exactBound.IsCompleted, "The actual helper Task must expire at exactly 10000ms, independently of caller scheduling");
        caught = null;
        try { await exactBound; }
        catch (Exception error) { caught = error; }
        AssertEqual(true, caught is TimeoutException, "The bounded helper must report its ten-second observation deadline");
        AssertEqual(false, incomplete.Task.IsCompleted, "Observation expiry must not cancel or complete the original action");
        incomplete.SetResult();

        var clock = new ManualStreamingTimeProvider();
        var observing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var observationRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? sameCompletion = null;
        dispatches = 0; runs = 0; observations = 0; caught = null; output.Clear();
        var bounded = ObserveNativeToolTipActionAsync("observation-timeout-contract", _ => { runs++; return Task.CompletedTask; },
            dispatch: (callback, _) => { dispatches++; queued = callback; throw outer; },
            observe: completion => { sameCompletion = completion; observations++; observing.SetResult(); return observationRelease.Task; }, write: output.Add, observationTimeProvider: clock);
        await observing.Task.WaitAsync(RegressionExecution.Timeout);
        clock.Advance(TimeSpan.FromMilliseconds(9999));
        AssertEqual(false, bounded.IsCompleted, "An incomplete observer must not retire before the ten-second boundary");
        AssertEqual(false, sameCompletion!.IsCompleted, "The original action remains pending before observation expiry");
        clock.Advance(TimeSpan.FromMilliseconds(1));
        try { await bounded.WaitAsync(RegressionExecution.Timeout); }
        catch (Exception error) { caught = error; }
        AssertEqual(true, ReferenceEquals(outer, caught), "Observation timeout must preserve the original outer exception");
        AssertEqual(1, observations, "The observation bound must not retry its observer");
        AssertEqual(1, dispatches, "The observation bound must not dispatch another action");
        AssertEqual(0, runs, "Observation expiry must not run replacement work");
        AssertEqual(false, sameCompletion.IsCompleted, "Observation expiry must leave the original completion pending");
        AssertEqual(false, observationRelease.Task.IsCompleted, "Observation expiry must not cancel the observed task");
        AssertEqual(0, output.Count, "Expiry retires output instead of granting another reporting allowance");
        await queued!();
        await sameCompletion.WaitAsync(RegressionExecution.Timeout);
        observationRelease.SetResult();
        AssertEqual(1, runs, "Only the same original queued action may complete after observation expiry");

        output.Clear(); runs = 0;
        await ObserveNativeToolTipActionAsync("success-contract", stage => { runs++; stage("buffered successful phase"); return Task.CompletedTask; },
            dispatch: (callback, _) => callback(), write: output.Add);
        AssertEqual(1, runs, "A successful action executes once");
        AssertEqual(1, output.Count, "Successful diagnostics must emit exactly one compact case summary");
        AssertEqual(false, output[0].Contains("buffered successful phase", StringComparison.Ordinal), "Success must not dump the detailed phase buffer");
    }

    private static async Task ObserveNativeToolTipActionAsync(string name, Func<Action<string>, Task> action,
        Func<Func<Task>, TimeSpan, Task>? dispatch = null, Func<Task, Task>? observe = null, Action<string>? write = null, TimeProvider? observationTimeProvider = null)
    {
        var executionTimeout = RegressionExecution.Timeout;
        var elapsed = Stopwatch.StartNew();
        var phases = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Exception? actionFailure = null;
        long enteredAt = -1;
        var phaseAttempts = 0;
        void Stage(string phase)
        {
            if (Interlocked.Increment(ref phaseAttempts) <= 256)
                phases.Enqueue($"{elapsed.ElapsedMilliseconds}ms thread={Environment.CurrentManagedThreadId}: {phase}");
        }
        Task ReportAsync(bool failed, bool observeCompletion) => RegressionDiagnostics.RunAsync(async retired =>
        {
            if (observeCompletion)
            {
                try
                {
                    await (observe ?? (pending => pending))(completion.Task).ConfigureAwait(false);
                    Stage("same action observation completed; original deadline remains failed");
                }
                catch (Exception error) { Stage($"same action observation ended ({error.GetType().Name}); original deadline remains failed"); }
            }
            if (failed)
            {
                foreach (var phase in phases)
                {
                    if (retired()) break;
                    try { (write ?? Console.WriteLine)($"[numeric-tooltip/{name}] {phase}"); } catch { }
                }
            }
            else if (!retired())
            {
                try { (write ?? Console.WriteLine)($"[numeric-tooltip/{name}] completed in {elapsed.ElapsedMilliseconds}ms; entry={Volatile.Read(ref enteredAt)}ms; phases={phases.Count}; native field lifecycle."); } catch { }
            }
        }, observationTimeProvider);
        Stage(FormattableString.Invariant($"queued with shared {executionTimeout.TotalSeconds}s async action deadline"));
        try
        {
            await (dispatch ?? ((callback, timeout) => RunOnStaThreadAsync(callback, timeout)))(async () =>
            {
                Interlocked.Exchange(ref enteredAt, elapsed.ElapsedMilliseconds);
                Stage("entered");
                try { await action(Stage); }
                catch (Exception error) { Volatile.Write(ref actionFailure, error); Stage($"action failed ({error.GetType().Name})"); throw; }
                finally { Stage("action completed after cleanup"); completion.TrySetResult(); }
            }, executionTimeout);
            await ReportAsync(false, false).ConfigureAwait(false);
        }
        catch (RegressionExecutionTimeoutException error) when (!ReferenceEquals(error, Volatile.Read(ref actionFailure)))
        {
            Stage(Volatile.Read(ref enteredAt) < 0 ? "outer deadline before entry; observing same action off STA for at most 10s" : "outer deadline after entry; observing same action off STA for at most 10s");
            await ReportAsync(true, true).ConfigureAwait(false);
            throw;
        }
        catch
        {
            await ReportAsync(true, false).ConfigureAwait(false);
            throw;
        }
    }

    private static Task BoundNativeToolTipObservation(Task observation, TimeProvider? timeProvider = null) =>
        RegressionDiagnostics.BoundAsync(observation, timeProvider);

    private static async Task SliderDragUsesNativeValueToolTipAsync(string culture, string field, Action<string> stage)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            stage($"culture {culture} begin");
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            stage("culture applied");
            var settings = new Settings { SelectedModel = "s2-pro", Speed = 1, Volume = -9.37, Temperature = .7, TopP = .7 };
            var context = CreateContext(settings: settings);
            var storage = (ContextProxy)(object)context;
            stage("viewmodel construction begin");
            using var vm = new SettingsViewModel(context, settings);
            stage("viewmodel construction end; CreateView construction/Light theme/nested Layout begin");
            var view = CreateView(vm);
            stage("CreateView construction/Light theme/nested Layout end; HwndSource construction begin");
            using var source = new HwndSource(new HwndSourceParameters("Fish Audio native tooltip fixture") { Width = 600, Height = 800, WindowStyle = 0, PositionX = -10000, PositionY = -10000 });
            stage("HwndSource construction end; source attach begin");
            source.RootVisual = view;
            stage("source attach end; attached Layout begin");
            Layout(view, 600);
            stage("attached Layout end");
            try
            {
                var (slider, display) = NumericDisplaySuite.Controls(view, field);
                stage($"{field} native peer construction/add begin");
                var nativePeer = new Slider();
                var row = (Panel)slider.Parent;
                row.Children.Add(nativePeer);
                stage($"{field} native peer added; Layout begin");
                Layout(view, 600);
                stage($"{field} native peer Layout end");
                AssertEqual(nativePeer.Template, slider.Template, "The numeric slider must retain the same resolved native theme template as Slider");
                stage($"{field} native peer remove begin");
                row.Children.Remove(nativePeer);
                stage($"{field} native peer removed; Layout begin");
                Layout(view, 600);
                stage($"{field} peer-removed Layout end; native bubble begin");
                var track = (Track)slider.Template.FindName("PART_Track", slider);
                var thumb = track.Thumb;
                var initial = slider.Value;
                var originalToolTip = new object();
                thumb.ToolTip = originalToolTip;
                var saves = storage.SaveCount;
                thumb.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
                var toolTip = thumb.ToolTip as ToolTip;
                AssertNotNull(toolTip, "Native dragging must show the current slider value");
                AssertEqual(true, toolTip!.IsOpen, "The native bubble opens at drag start");
                AssertEqual(initial.ToString("N2", CultureInfo.CurrentCulture), toolTip.Content, "The tooltip must use two decimal places in the display culture");
                AssertEqual(thumb, toolTip.PlacementTarget, "The value bubble must remain anchored to the actual thumb");
                AssertEqual(PlacementMode.Custom, toolTip.Placement, "Dragging retains native placement");
                AssertEqual(saves, storage.SaveCount, "Starting a drag must not save");
                stage($"{field} native bubble opened; drag begin");
                var distance = .01 / (slider.Maximum - slider.Minimum) * (track.ActualWidth - thumb.ActualWidth);
                thumb.RaiseEvent(new DragDeltaEventArgs(distance, 0) { RoutedEvent = Thumb.DragDeltaEvent });
                var expected = (double)((decimal)initial + .01m);
                AssertEqual(true, Math.Abs(slider.Value - expected) < 1e-9, "Actual native thumb dragging must allow one-hundredth increments");
                AssertEqual(expected.ToString("F2"), display.Text, "The numeric label follows the drag immediately");
                AssertEqual(display.Text, toolTip.Content, "The open bubble follows the same number as the display");
                AssertEqual(saves + 1, storage.SaveCount, "A single drag increment saves once");
                stage($"{field} bubble updated; Layout begin");
                Layout(view, 600);
                var current = slider.Value;
                AssertEqual(false, Wheel(thumb, -120).Handled, "Wheel during dragging must still reach the page");
                slider.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseLeaveEvent });
                await Dispatcher.Yield(DispatcherPriority.ContextIdle);
                AssertEqual(current, slider.Value, "A wheel event cannot move the thumb during a drag");
                AssertEqual(true, toolTip.IsOpen, "Leaving while dragging retains the native bubble");
                AssertEqual(display.Text, toolTip.Content, "The drag bubble keeps its current value");
                thumb.RaiseEvent(new DragCompletedEventArgs(0, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
                AssertEqual(false, toolTip.IsOpen, "Completing a drag closes its native bubble");
                AssertEqual(originalToolTip, thumb.ToolTip, "Drag completion restores the original thumb tooltip");
                AssertEqual(saves + 1, storage.SaveCount, "Wheel and drag completion must not add a save");
                stage($"{field} drag completed and tooltip restored");
            }
            finally { stage("source then viewmodel cleanup begin"); }
        }
        finally
        {
            stage("owned resource scope exited; culture restoration begin");
            CultureInfo.CurrentCulture = previousCulture;
            stage("culture restoration end");
        }
    }

    private static async Task DragToolTipFollowsTemplateAndUnloadAsync()
    {
        var settings = new Settings { SelectedModel = "s2-pro", Speed = 1 };
        var context = CreateContext(settings: settings);
        var storage = (ContextProxy)(object)context;
        using var vm = new SettingsViewModel(context, settings);
        var view = CreateView(vm);
        using var source = new HwndSource(new HwndSourceParameters("Fish Audio tooltip ownership fixture") { Width = 600, Height = 800, WindowStyle = 0, PositionX = -10000, PositionY = -10000 });
        source.RootVisual = view;
        Layout(view, 600);
        var slider = Logical(view).OfType<Slider>().Single(item => BindingOperations.GetBinding(item, Slider.ValueProperty)?.Path.Path == "Speed");
        var track = (Track)slider.Template.FindName("PART_Track", slider);
        var originalToolTip = new object();
        track.Thumb.ToolTip = originalToolTip;
        var saves = storage.SaveCount;
        var initial = slider.Value;
        track.Thumb.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
        var toolTip = (ToolTip)track.Thumb.ToolTip;
        AssertEqual(true, toolTip.IsOpen, "The original thumb owns the open drag bubble");
        var nativeTemplate = slider.Template;
        slider.Template = null;
        slider.ApplyTemplate();
        slider.Template = nativeTemplate;
        Layout(view, 600);
        AssertEqual(false, toolTip.IsOpen, "Reapplying a template closes the old thumb's bubble");
        AssertEqual(originalToolTip, track.Thumb.ToolTip, "The removed thumb regains its original tooltip");
        var replacement = (Track)slider.Template.FindName("PART_Track", slider);
        AssertEqual(false, ReferenceEquals(track.Thumb, replacement.Thumb), "The template lifecycle fixture must create a replacement thumb");
        var replacementOriginal = new object();
        replacement.Thumb.ToolTip = replacementOriginal;
        AssertEqual(false, Wheel(replacement.Thumb, 120).Handled, "Template changes preserve page wheel routing");
        AssertEqual(replacementOriginal, replacement.Thumb.ToolTip, "Wheel cannot open the replacement thumb's bubble");
        replacement.Thumb.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
        var replacementToolTip = (ToolTip)replacement.Thumb.ToolTip;
        AssertEqual(replacement.Thumb, replacementToolTip.PlacementTarget, "The native popup follows the replacement thumb");
        await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        AssertEqual(true, replacementToolTip.IsOpen, "The replacement thumb's popup remains open through native dispatcher work");
        slider.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
        AssertEqual(false, replacementToolTip.IsOpen, "The replacement thumb's popup closes on unload");
        AssertEqual(replacementOriginal, replacement.Thumb.ToolTip, "Unload restores the replacement thumb's original tooltip");
        AssertEqual(initial, slider.Value, "Template replacement and unload preserve the bound value");
        AssertEqual(saves, storage.SaveCount, "Tooltip lifecycle work must not save");
    }

    private static void EmptyFavoritesStayVisibleOutsideCollapsedResults()
    {
        var settings = new Settings();
        var cache = new VoiceMetadataCache();
        using var vm = new SettingsViewModel(CreateContext(settings: settings, pluginSettingsDirectoryPath: CreateTempDirectory()), settings, null, null, voiceMetadataCache: cache);
        vm.BrowseMode = VoiceBrowseMode.Favorites;
        var view = CreateView(vm);
        var toggle = (ToggleButton)view.FindName("FavoriteVoicesToggle");
        var header = (FrameworkElement)LogicalTreeHelper.GetParent(toggle);
        var body = (FrameworkElement)view.FindName("FavoriteVoicesBody");
        var empty = Logical(view).OfType<TextBlock>().Single(block => block.Text == view.FindResource("STranslate_Plugin_Tts_FishAudio_Favorites_Empty").ToString());
        AssertEqual(Visibility.Collapsed, header.Visibility, "An empty Favorites tab must hide the entire count/fold row");
        AssertEqual(true, Shown(empty), "An empty Favorites tab must show only its existing localized empty hint");
        var items = Enumerable.Range(1, 7).Select(number => new VoiceSearchItem { Id = number.ToString("x32"), Title = $"Voice {number}" }).ToArray();
        foreach (var item in items)
        {
            cache.Put(VoiceMetadata.FromCachedVoice(item.Id, new() { Title = item.Title }));
            vm.ToggleFavoriteCommand.Execute(item);
        }
        Layout(view, 400);
        AssertEqual(Visibility.Visible, header.Visibility, "Nonempty Favorites must restore the count/fold row");
        AssertEqual(6, vm.FavoriteResults.Count, "Nonempty Favorites must retain its existing six-card pages");
        AssertEqual(true, vm.ShowFavoritePagination, "Seven favorites must retain the existing pager");
        vm.FavoriteNextPageCommand.Execute(null);
        AssertEqual(1, vm.FavoriteResults.Count, "The final favorite page must remain intact");
        toggle.IsChecked = false;
        Layout(view, 400);
        AssertEqual(Visibility.Collapsed, body.Visibility, "Nonempty Favorites must retain its remembered fold behavior");
        foreach (var item in items) vm.ToggleFavoriteCommand.Execute(item);
        Layout(view, 400);
        AssertEqual(0, vm.FavoriteCount, "The test must remove the final favorite through the real store command");
        AssertEqual(false, toggle.IsChecked, "Removing the final favorite must preserve the remembered fold state");
        AssertEqual(Visibility.Collapsed, header.Visibility, "Removing the final favorite must hide count and fold controls");
        AssertEqual(false, vm.ShowFavoritePagination, "Removing the final favorite must hide the pager");
        AssertEqual(true, Shown(empty), "Removing the last favorite while folded must still reveal the empty hint");
        vm.FavoritesError = "Synthetic storage failure";
        Layout(view, 400);
        AssertEqual(false, Shown(empty), "A storage failure must not be reported as an empty collection");
        var error = Logical(view).OfType<TextBlock>().Single(block => BindingOperations.GetBinding(block, TextBlock.TextProperty)?.Path.Path == "FavoritesError");
        AssertEqual(true, Shown(error), "Storage errors must remain visible even if the prior results were folded");
    }

    private static void VoiceTitlesExposeCopyOnlyActions(string language, double width, VoiceBrowseMode mode)
    {
        var directory = CreateTempDirectory();
        var selectedId = new string('a', 32);
        var searchId = new string('b', 32);
        var byId = new string('c', 32);
        var favoriteId = new string('d', 32);
        using (var favorites = new FavoriteVoiceStore(directory)) favorites.SetFavorite(favoriteId, true);
        var favoriteFile = File.ReadAllText(Path.Combine(directory, FavoriteVoiceStore.FileName));
        var settings = new Settings { VoiceId = selectedId, CachedVoice = new() { Title = "Selected title", Description = "Selected description", AuthorName = "Selected author" } };
        var cache = new VoiceMetadataCache();
        cache.Put(VoiceMetadata.FromCachedVoice(favoriteId, new() { Title = "Favorite title", Description = "Favorite description", AuthorName = "Favorite author" }));
        var snackbar = new TestSnackbar();
        var (service, http) = TestHttpServiceProxy.Create();
        var context = CreateContext(settings: settings, snackbar: snackbar, httpService: service, pluginSettingsDirectoryPath: directory);
        var storage = (ContextProxy)(object)context;
        var writes = new List<string>();
        var failClipboard = false;
        using var vm = new SettingsViewModel(context, settings, null, null, voiceMetadataCache: cache,
            copyVoiceIdToClipboard: text => { if (failClipboard) throw new InvalidOperationException("Synthetic clipboard failure"); writes.Add(text); });
        vm.SearchResults = [new VoiceSearchItem { Id = searchId, Title = "Search title", Description = "Search description", AuthorName = "Search author" }];
        vm.ByIdResults = [new VoiceSearchItem { Id = byId, Title = "By ID title", Description = "By ID description", AuthorName = "By ID author" }];
        vm.HasSearched = true;
        var view = CreateView(vm);
        view.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(FindRepoFile($"STranslate.Plugin.Tts.FishAudio/Languages/{language}.xaml"), UriKind.Absolute) });
        using var source = new HwndSource(new HwndSourceParameters("Fish Audio title copy tooltip fixture") { Width = 640, Height = 2000, WindowStyle = 0, PositionX = -10000, PositionY = -10000 });
        source.RootVisual = view;
        var cardId = mode switch { VoiceBrowseMode.Search => searchId, VoiceBrowseMode.ById => byId, _ => favoriteId };
        vm.BrowseMode = mode;
        Layout(view, width);
        var titles = Visuals(view).OfType<Button>().Where(button => ReferenceEquals(button.Command, vm.CopyVoiceIdCommand) && Shown(button)).ToArray();
        AssertEqual(2, titles.Length, "Only the selected title and the visible browse title must expose copy actions");
        AssertEnumerableEqual(new[] { selectedId, cardId }.Order(), titles.Select(button => (string)button.CommandParameter).Order(), "All four title locations must pass their canonical voice ID");
        foreach (var title in titles)
        {
            AssertEqual(view.FindResource("STranslate_Plugin_Tts_FishAudio_CopyVoiceId"), AutomationProperties.GetName(title), "Title copy actions retain the localized action name");
            var text = (TextBlock)title.Content;
            var icon = (System.Windows.Shapes.Path)title.Template.FindName("CopyIcon", title);
            AssertEqual(true, title.Focusable && KeyboardNavigation.GetIsTabStop(title) && ToolTipService.GetIsEnabled(title),
                "The existing copy button remains keyboard accessible with its own tooltip");
            AssertEqual(false, Visuals(title).OfType<UIElement>().Any(child => child.Focusable || child is ButtonBase),
                "The icon adds no keyboard stop or nested action");
            var tooltip = (ToolTip)title.ToolTip;
            tooltip.PlacementTarget = title;
            tooltip.IsOpen = true;
            try
            {
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                var tooltipText = Visuals(tooltip).OfType<TextBlock>().ToArray();
                AssertEqual(true, tooltipText.Any(block => block.Text == (string)view.FindResource("STranslate_Plugin_Tts_FishAudio_CopyVoiceId")), "The native tooltip keeps the localized Copy Voice ID caption");
                AssertEqual(true, tooltipText.Any(block => block.Text == text.Text && block.TextTrimming == TextTrimming.None), "The same tooltip includes the full untruncated title");
                AssertEqual<object?>(null, text.ToolTip, "Hovering the title text cannot replace the copy hint with a child tooltip");
                AssertEqual(text.Text, AutomationProperties.GetHelpText(text), "The full title remains available to automation");
                AssertEqual(text.Text, AutomationProperties.GetHelpText(title), "The copy button exposes the full title alongside its localized action name");
            }
            finally { tooltip.IsOpen = false; }
            Near(text.ActualHeight, title.ActualHeight, "The title and copy icon must preserve the title's native line height");
            AssertEqual(0, Visuals(title).OfType<Border>().Count(), "Copyable titles must not gain a rectangular button surround");
            // Native input filters hidden/non-hit-testable sibling panels; a raw
            // visual hit can otherwise select their retained layout geometry.
            var iconLeft = icon.TranslatePoint(new Point(), title).X;
            foreach (var x in new[] { title.ActualWidth / 2, text.ActualWidth / 2, iconLeft - 2.5, iconLeft + .5, iconLeft + 6, iconLeft + 11.5 })
            {
                var point = title.TranslatePoint(new Point(x, title.ActualHeight / 2), view);
                var hit = view.InputHitTest(point) as UIElement;
                AssertEqual(true, hit is not null && hit != icon && IsInside(hit, title),
                    $"The title, gap and icon hit the same copy button ({language}/{width}/{mode}/{x})");
                var cursor = new QueryCursorEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.QueryCursorEvent, Cursor = Cursors.Arrow };
                hit!.RaiseEvent(cursor);
                AssertEqual(Cursors.Hand, cursor.Cursor, "The entire copy action resolves the scoped Hand cursor");
            }
            if (width == 640 && mode == VoiceBrowseMode.Search)
            {
                var size = title.RenderSize;
                // Use a local accent in the offline source without changing the host palette.
                title.Resources["AccentFillColorDefaultBrush"] = Brushes.DodgerBlue;
                try
                {
                    SetNativeState(title, "IsMouseOverPropertyKey", true, typeof(UIElement));
                    Layout(view, width);
                    AssertEqual(Brushes.DodgerBlue, icon.Stroke, "Hover highlights the existing copy outline");
                    AssertEqual(size, title.RenderSize, "Hover preserves the complete title hit area");
                }
                finally
                {
                    SetNativeState(title, "IsMouseOverPropertyKey", false, typeof(UIElement));
                    title.Resources.Remove("AccentFillColorDefaultBrush");
                }
                AssertEqual(view.FindResource("TextFillColorSecondaryBrush"), icon.Stroke, "The copy icon remains visible after hover");
            }
            var successes = snackbar.SuccessCount;
            var before = writes.Count;
            typeof(Button).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(title, null);
            AssertEqual(before + 1, writes.Count, "A title click must write exactly one clipboard value");
            AssertEqual(successes + 1, snackbar.SuccessCount, "A single title action shows exactly one success message");
            AssertEqual((string)title.CommandParameter, writes[^1], "The clicked title must copy its own complete voice ID");
            AssertEqual("STranslate_Plugin_Tts_FishAudio_CopyVoiceId_Success", snackbar.LastSuccess, "A successful clipboard write must use the host success snackbar");
        }
        foreach (var text in Visuals(view).OfType<TextBlock>().Where(text => Shown(text) && (text.Text == "·" || text.Text.EndsWith("description", StringComparison.Ordinal) || text.Text.EndsWith("author", StringComparison.Ordinal))))
        {
            AssertEqual(false, HasButtonAncestor(text), "Author, dot and description remain outside the dedicated copy button");
            var hit = view.InputHitTest(text.TranslatePoint(new Point(text.ActualWidth / 2, text.ActualHeight / 2), view)) as DependencyObject;
            AssertEqual(true, hit is not null && !HasButtonAncestor(hit) && hit is not Button, "The actual visible ordinary-text hit is not covered by a copy/action button");
            var before = writes.Count;
            text.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.MouseDownEvent });
            text.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.MouseUpEvent });
            AssertEqual(before, writes.Count, "Routed author/dot/description clicks cannot copy through a card-wide handler");
        }
        if (width == 640 && mode == VoiceBrowseMode.Search)
        {
            var selected = titles.Single(title => Equals(title.CommandParameter, selectedId));
            var originalWidth = selected.ActualWidth;
            var copied = writes.Count;
            var results = vm.SearchResults;
            vm.SearchResults = [new VoiceSearchItem { Id = "invalid", Title = "Invalid ID" }];
            vm.CachedVoiceId = "invalid";
            Layout(view, width);
            var invalid = Visuals(view).OfType<Button>().Single(button => ReferenceEquals(button.Command, vm.CopyVoiceIdCommand)
                && !ReferenceEquals(button, selected) && Shown(button));
            AssertPassiveTitle(invalid, "Invalid ID");
            AssertPassiveTitle(selected, "Selected title");
            Near(originalWidth - 17, selected.ActualWidth, "An ID-only change releases the icon space even if the title is unchanged");

            vm.CachedVoiceId = selectedId;
            vm.SearchResults = results;
            Layout(view, width);
            Near(originalWidth, selected.ActualWidth, "Restoring the valid ID restores the icon space");
            AssertEqual(true, selected.Focusable && ToolTipService.GetIsEnabled(selected), "Restoring the ID re-enables title navigation and feedback");
            AssertEqual(Visibility.Visible, ((UIElement)selected.Template.FindName("CopyIcon", selected)).Visibility, "The icon returns with a valid ID");

            vm.CachedVoiceId = null;
            Layout(view, width);
            AssertPassiveTitle(selected, (string)view.FindResource("STranslate_Plugin_Tts_FishAudio_RandomVoice"));
            vm.CachedVoiceId = selectedId;
            Layout(view, width);
            AssertEqual(copied, writes.Count, "Changing copy availability never writes the clipboard");
        }
        if (width == 640 && mode == VoiceBrowseMode.Favorites)
        {
            var successes = snackbar.SuccessCount;
            var copied = writes.Count;
            failClipboard = true;
            vm.CopyVoiceIdCommand.Execute(selectedId);
            AssertEqual(copied, writes.Count, "A failed clipboard operation must not report a completed write");
            AssertEqual(successes, snackbar.SuccessCount, "A failed clipboard operation must never produce a false success toast");
            AssertEqual("STranslate_Plugin_Tts_FishAudio_CopyVoiceId_Failed", snackbar.LastError, "Clipboard failure must use the localized host error snackbar");
            foreach (var invalid in new[] { "", "partial", selectedId + "\n", selectedId.ToUpperInvariant() })
            {
                AssertEqual(false, vm.CopyVoiceIdCommand.CanExecute(invalid), "Only canonical voice IDs may be copied");
                vm.CopyVoiceIdCommand.Execute(invalid);
            }
            AssertEqual(copied, writes.Count, "Invalid copy parameters must never reach the clipboard boundary");
        }
        AssertEqual(selectedId, settings.VoiceId, "Copying titles must never Apply or Clear a voice");
        AssertEqual(0, storage.SaveCount, "Copying titles must not persist unrelated settings");
        AssertEqual(favoriteFile, File.ReadAllText(Path.Combine(directory, FavoriteVoiceStore.FileName)), "Copying titles must preserve favorites exactly");
        AssertEqual(null, vm.PreviewingVoiceId, "Copying titles must not start preview playback");
        AssertEqual(null, vm.PreparingPreviewVoiceId, "Copying titles must not start preview preparation");
        AssertEqual(0, http.GetCallCount + http.GetAsStreamCallCount + http.PostAsBytesCallCount, "Copying any title must not call Fish Audio");
        if (width == 640 && mode == VoiceBrowseMode.Favorites)
        {
            foreach (var suffix in new[] { "", "_Success", "_Failed" })
                AssertNotNull(view.TryFindResource("STranslate_Plugin_Tts_FishAudio_CopyVoiceId" + suffix), "Every copy action and snackbar string must exist in all seven UI locales");
        }
    }

    private static void AssertPassiveTitle(Button title, string expected)
    {
        AssertEqual(expected, ((TextBlock)title.Content).Text, "An unavailable copy action still shows its original label");
        AssertEqual(expected, AutomationProperties.GetName(title), "A passive title does not advertise a copy action");
        AssertEqual(false, title.IsEnabled || title.Focusable || ToolTipService.GetIsEnabled(title),
            "Invalid and random voices expose no copy shortcut, keyboard entry or tooltip");
        AssertEqual(Visibility.Collapsed, ((UIElement)title.Template.FindName("CopyIcon", title)).Visibility, "The passive title hides the icon");
        AssertEqual(new Thickness(), title.Padding, "The passive label reserves no icon space");
    }

    private static bool IsInside(DependencyObject child, DependencyObject owner)
    {
        for (DependencyObject? current = child; current is not null; current = VisualTreeHelper.GetParent(current))
            if (ReferenceEquals(current, owner)) return true;
        return false;
    }

    private static bool HasButtonAncestor(DependencyObject child)
    {
        for (var parent = VisualTreeHelper.GetParent(child); parent is not null; parent = VisualTreeHelper.GetParent(parent))
            if (parent is Button) return true;
        return false;
    }

    private static MouseWheelEventArgs Wheel(UIElement target, int delta)
    {
        var args = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, delta) { RoutedEvent = Mouse.PreviewMouseWheelEvent };
        target.RaiseEvent(args);
        if (!args.Handled) { args.RoutedEvent = Mouse.MouseWheelEvent; target.RaiseEvent(args); }
        return args;
    }
    internal static void SetNativeState(DependencyObject target, string key, object value, Type owner) =>
        target.SetValue((DependencyPropertyKey)owner.GetField(key, BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!, value);
    private static Color Blend(Color background, Color overlay, double opacity)
    {
        var alpha = opacity * overlay.A / 255d;
        return Color.FromRgb((byte)Math.Round(background.R * (1 - alpha) + overlay.R * alpha), (byte)Math.Round(background.G * (1 - alpha) + overlay.G * alpha), (byte)Math.Round(background.B * (1 - alpha) + overlay.B * alpha));
    }
    private static Color RenderFill(Brush fill)
    {
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen()) context.DrawRectangle(fill, null, new Rect(0, 0, 1, 1));
        var bitmap = new RenderTargetBitmap(1, 1, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixel = new byte[4];
        bitmap.CopyPixels(pixel, 4, 0);
        return Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
    }
    private static void NearColor(Color expected, Color actual, string message) => AssertEqual(true,
        Math.Abs(expected.R - actual.R) <= 1 && Math.Abs(expected.G - actual.G) <= 1 && Math.Abs(expected.B - actual.B) <= 1 && actual.A == 255,
        $"{message}: expected {expected}, actual {actual}");
    private static TextBox BoundInput(DependencyObject root, string property) => Logical(root).OfType<TextBox>().Single(input => BindingOperations.GetBinding(input, TextBox.TextProperty)?.Path.Path == property);
    private static void Near(double expected, double actual, string message) => AssertEqual(true, Math.Abs(expected - actual) < .01, $"{message}: expected {expected}, actual {actual}");
    private static void Layout(FrameworkElement view, double width) => SettingsLayoutSuite.Layout(view, width);
    private static bool Shown(DependencyObject element)
    {
        for (DependencyObject? current = element; current is not null; current = VisualTreeHelper.GetParent(current)) if (current is UIElement ui && ui.Visibility != Visibility.Visible) return false;
        return true;
    }
    private static IEnumerable<DependencyObject> Logical(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()) { yield return child; foreach (var item in Logical(child)) yield return item; }
    }
    private static IEnumerable<DependencyObject> Visuals(DependencyObject root)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++) { var child = VisualTreeHelper.GetChild(root, index); yield return child; foreach (var item in Visuals(child)) yield return item; }
    }
}
