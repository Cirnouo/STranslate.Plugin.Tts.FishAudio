using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using iNKORE.UI.WPF.Modern;
using iNKORE.UI.WPF.Modern.Controls;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.View;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using static ContextProxy;
using static SettingsLayoutSuite;
using static TestAssertions;

internal static class NumericDisplaySuite
{
    internal static IReadOnlyList<(string Language, string Culture)> Cultures { get; } =
        [("en", "en-US"), ("zh-cn", "zh-CN"), ("zh-tw", "zh-TW"), ("ja", "ja-JP"), ("ko", "ko-KR"), ("ru", "ru-RU"), ("tr", "tr-TR"), ("en", "de-DE")];

    private static readonly (string Property, double Minimum, double Maximum, double Expected)[] Fields =
        [("Speed", .5, 2, .83), ("Volume", -10, 10, -9.37), ("Temperature", 0, 1, .82), ("TopP", .05, 1, .82)];

    internal static (NumericSlider Slider, TextBlock Display) Controls(SettingsView view, string property)
    {
        var display = (TextBlock)view.FindName(property + "Value");
        var row = (Panel)display.Parent;
        var slider = row.Children.OfType<NumericSlider>().Single();
        AssertEqual(property, BindingOperations.GetBinding(slider, Slider.ValueProperty)?.Path.Path, $"{property} has its own slider");
        var binding = BindingOperations.GetBinding(display, TextBlock.TextProperty);
        AssertEqual(property, binding?.Path.Path, $"{property} reads the same setting as the slider");
        AssertEqual(BindingMode.OneWay, binding!.Mode, $"{property} only projects the committed setting");
        AssertEqual(2, row.Children.Count, $"{property} has only its slider and number, without a unit or editor");
        return (slider, display);
    }

    internal static void CompactGeometryForCulture(string language, string culture, bool dark, double dpi)
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            var settings = new Settings { SelectedModel = "s2-pro", Speed = 1.25, Volume = -10, Temperature = 0, TopP = .05 };
            var context = CreateContext(settings: settings);
            var storage = (ContextProxy)(object)context;
            using var vm = new SettingsViewModel(context, settings);
            var view = CreateLocalizedView(vm, language);
            SetTheme(dark);
            Layout(view);
            typeof(VisualTreeHelper).GetMethod("SetRootDpi", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [view, new DpiScale(dpi, dpi)]);
            foreach (var (width, targetDark) in new[] { (640d, dark), (600d, dark), (600d, !dark), (600d, dark), (480d, dark), (400d, dark), (320d, dark) })
            {
                if (width == 600) SetTheme(targetDark);
                Layout(view, width);
                if (width <= 400)
                {
                    // The host normally enters the wrapped state after Loaded.
                    foreach (var field in Fields)
                    {
                        var row = (Panel)((TextBlock)view.FindName(field.Property + "Value")).Parent;
                        AssertEqual(true, VisualStateManager.GoToState((SettingsCard)row.Parent, "RightWrapped", false),
                            "Narrow settings cards retain the native wrapped layout");
                    }
                    Layout(view, width);
                }
                foreach (var field in Fields)
                {
                    var (slider, display) = Controls(view, field.Property);
                    var row = (Panel)display.Parent;
                    var name = $"{language}/{culture}/{targetDark}/{dpi * 100}%/{width}/{field.Property}";
                    AssertEqual(new Size(270, 32), row.RenderSize, $"{name} retains the settings row dimensions");
                    AssertEqual(180d, slider.ActualWidth, $"{name} retains the native track allocation");
                    AssertEqual(82d, display.ActualWidth, $"{name} uses the full remaining value column");
                    var origin = display.TranslatePoint(new Point(), row);
                    Near(188, origin.X, $"{name} reserves the slider and eight DIP gap");
                    Near(row.ActualHeight / 2, origin.Y + display.ActualHeight / 2, $"{name} centers the line vertically");
                    AssertEqual(true, origin.Y >= 0 && display.TranslatePoint(new Point(display.ActualWidth, 0), view).X <= width + .01,
                        $"{name} fits the responsive card");
                    AssertEqual(TextAlignment.Center, display.TextAlignment, $"{name} centers the text");
                    AssertEqual(false, display.Focusable, $"{name} is passive");
                    AssertEqual(view.FindResource($"STranslate_Plugin_Tts_FishAudio_{field.Property}"), AutomationProperties.GetName(slider),
                        $"{name} gives the interactive slider its localized name");
                    var actualDpi = VisualTreeHelper.GetDpi(display);
                    AssertEqual((dpi, dpi), (actualDpi.DpiScaleX, actualDpi.DpiScaleY), $"{name} inherits actual root DPI");
                    var expected = slider.Value.ToString("F2", CultureInfo.CurrentCulture);
                    AssertEqual(expected, display.Text, $"{name} shows only the number in the current culture");
                    var glyphs = NumericGlyphObservation.Read(display, row);
                    NumericGlyphObservation.AssertText(glyphs, expected, name);
                    var first = glyphs[0].Baseline.X;
                    var last = glyphs[^1].Baseline.X + glyphs[^1].Advance.X;
                    Near(origin.X + display.ActualWidth / 2, (first + last) / 2, $"{name} centers the complete native glyph advances");
                    AssertEqual(true, first >= origin.X && last <= row.ActualWidth, $"{name} fits the full signed decimal");
                    foreach (var glyph in glyphs)
                    {
                        AssertEqual(slider.FontSize, glyph.EmSize, $"{name} preserves the native number size");
                        AssertEqual(view.FindResource("TextFillColorPrimaryBrush"), glyph.Brush, $"{name} follows the current primary text brush");
                    }
                }
            }
            AssertEqual(0, storage.SaveCount, "Layout, DPI and theme changes do not save numeric settings");

            void SetTheme(bool targetDark)
            {
                view.Resources.MergedDictionaries.OfType<ThemeResources>().Single().RequestedTheme = targetDark ? ApplicationTheme.Dark : ApplicationTheme.Light;
                ThemeManager.SetRequestedTheme(view, targetDark ? ElementTheme.Dark : ElementTheme.Light);
            }
        }
        finally { CultureInfo.CurrentCulture = originalCulture; }
    }

    internal static void KeyboardAndReload(string language, string culture)
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            var settings = new Settings { SelectedModel = "s2-pro", ApiKey = AppliedKey, Speed = .82, Volume = -9.38, Temperature = .81, TopP = .81 };
            var context = CreateContext(settings: settings);
            var storage = (ContextProxy)(object)context;
            string? saved = null;
            storage.SaveSettings = value => saved = JsonSerializer.Serialize(value);
            using var vm = new SettingsViewModel(context, settings);
            var view = CreateLocalizedView(vm, language);
            Layout(view, 400);
            foreach (var (property, minimum, maximum, expected) in Fields)
            {
                var (slider, display) = Controls(view, property);
                AssertEqual((minimum, maximum), (slider.Minimum, slider.Maximum), $"{property} retains its exact range");
                AssertEqual((.01, .01), (slider.TickFrequency, slider.SmallChange), $"{property} supports hundredth pointer and keyboard steps");
                AssertEqual(true, slider.IsMoveToPointEnabled && slider.IsSnapToTickEnabled, $"{property} snaps track clicks and dragging");
                AssertEqual(true, slider.Focusable && KeyboardNavigation.GetIsTabStop(slider), $"{property} remains keyboard accessible");
                var initial = slider.Value;
                var saves = storage.SaveCount;
                var row = (Panel)display.Parent;
                var center = display.TranslatePoint(new Point(display.ActualWidth / 2, display.ActualHeight / 2), row);
                var hit = VisualTreeHelper.HitTest(row, center)?.VisualHit;
                AssertEqual(display, hit, $"{property} clicks hit the text itself");
                foreach (var route in new[] { Mouse.PreviewMouseDownEvent, Mouse.MouseDownEvent, Mouse.PreviewMouseUpEvent, Mouse.MouseUpEvent })
                    display.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = route });
                Layout(view, 400);
                AssertEqual(display, Controls(view, property).Display, $"{property} click keeps the same display");
                AssertEqual(Visibility.Visible, display.Visibility, $"{property} click does not open an editor");
                AssertEqual(initial, slider.Value, $"{property} click preserves the number");
                AssertEqual(saves, storage.SaveCount, $"{property} click cannot save");

                Slider.IncreaseSmall.Execute(null, slider);
                AssertEqual(true, Math.Abs(expected - slider.Value) < 1e-9, $"{property} keyboard command advances by one hundredth");
                AssertEqual(expected.ToString("F2"), display.Text, $"{property} follows the keyboard command immediately");
                AssertEqual(saves + 1, storage.SaveCount, $"{property} keyboard step saves once");
            }
            AssertEqual(AppliedKey, settings.ApiKey, "Numeric changes preserve unrelated settings");
            AssertNotNull(saved, "Keyboard commands must reach host storage");
            var loaded = JsonSerializer.Deserialize<Settings>(saved!)!;
            var loadedContext = CreateContext(settings: loaded);
            var now = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero);
            SettingsStore.Load(loadedContext, now);
            using var reopened = new SettingsViewModel(loadedContext, loaded);
            var reopenedView = CreateLocalizedView(reopened, language);
            Layout(reopenedView, 600);
            foreach (var field in Fields)
            {
                var (slider, display) = Controls(reopenedView, field.Property);
                AssertEqual(field.Expected, slider.Value, $"{field.Property} retains hundredths after save and reload");
                AssertEqual(field.Expected.ToString("F2"), display.Text, $"{field.Property} reopens at the saved value");
            }
            AssertEqual(false, SettingsNormalizer.Normalize(loaded, now), "Display precision normalization is idempotent");
        }
        finally { CultureInfo.CurrentCulture = originalCulture; }
    }

    private static SettingsView CreateLocalizedView(SettingsViewModel vm, string language)
    {
        var view = CreateThemedView(vm);
        view.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(FindRepoFile($"STranslate.Plugin.Tts.FishAudio/Languages/{language}.xaml"), UriKind.Absolute) });
        return view;
    }

    private static void Near(double expected, double actual, string message) =>
        AssertEqual(true, Math.Abs(expected - actual) < .01, $"{message}; expected {expected:F4}, actual {actual:F4}");
}
