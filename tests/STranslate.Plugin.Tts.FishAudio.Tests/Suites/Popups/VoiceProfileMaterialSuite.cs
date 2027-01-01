using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.View;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using static ContextProxy;
using static StaTestHost;
using static TestAssertions;

internal static class VoiceProfileMaterialSuite
{
    // Keep existing runner selectors while the profile menu exercises the right-aligned popup.
    internal static IReadOnlyList<(string Id, Func<Task> Run)> CreateMaterialCases()
    {
        var cases = new List<(string Id, Func<Task> Run)>
        {
            ("popup.search-adjustment/native/material-own-source", () => RunOnStaThreadAsync(PopupMaterialUsesItsOwnNonlayeredSource)),
        };
        foreach (var supported in new[] { false, true })
        foreach (var (name, result) in new[]
        {
            ("mica", new PopupBackdropResult(0, 0, 2)),
            ("acrylic", new PopupBackdropResult(0, 0, 3)),
            ("readback-failure", new PopupBackdropResult(0, unchecked((int)0x80004005), 2)),
            ("frame-failure", new PopupBackdropResult(unchecked((int)0x80004005), 0, 2)),
        })
            cases.Add(($"popup.search-adjustment/native/material-fallback/{(supported ? "supported" : "unsupported")}/{name}",
                () => RunOnStaThreadAsync(() => PopupMaterialFallbackAndSourceLifetimes(supported, result))));
        return cases;
    }

    private static void PopupMaterialUsesItsOwnNonlayeredSource()
    {
        var settings = new Settings();
        using var vm = new SettingsViewModel(CreateContext(settings: settings), settings);
        var view = SettingsLayoutSuite.CreateThemedView(vm);
        using var ownerSource = Attach(view);
        var picker = (VoiceProfileControl)view.FindName("VoiceProfilePicker");
        var surface = picker.PopupSurface;
        var material = picker.Material;
        try
        {
            Click(picker.ProfileTrigger);
            AssertEqual(true, picker.ProfilePopup.IsOpen, "The profile trigger opens its compiled popup");
            var popupSource = (HwndSource)PresentationSource.FromVisual(surface);
            AssertEqual(false, ReferenceEquals(ownerSource, popupSource), "Material must target the exact Popup source, never the host source");
            AssertEqual(popupSource.Handle, material.Handle, "The profile menu owns only its live popup source");
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
                AssertEqual(false, popupSource.UsesPerPixelOpacity, "The supported Mica compatibility path must create a nonlayered Popup before applying DWM material");
            Console.WriteLine($"[popup-material/profile] hwnd=0x{popupSource.Handle:X}; owner=0x{ownerSource.Handle:X}; layered={popupSource.UsesPerPixelOpacity}; frameHR=0x{material.Result.FrameHResult:X8}; readHR=0x{material.Result.ReadbackHResult:X8}; type={material.Result.BackdropType}; accepted={material.AttributeAccepted}; visibleMaterial=UNVERIFIED");
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621) && material.Failure is null && material.Result.FrameHResult >= 0 && material.Result.ReadbackHResult >= 0)
                AssertEqual(2, material.Result.BackdropType, "The toolkit request must read back the host Mica family, never Desktop Acrylic");
            AssertEqual(material.AttributeAccepted, surface.Background is SolidColorBrush { Color.A: 0 }, "Only a successful exact-HWND frame/readback enables a transparent WPF surface");
            Click(picker.ProfileTrigger);
            AssertEqual(IntPtr.Zero, material.Handle, "Closing the menu retires the owned popup source");
        }
        finally { picker.ClosePopup(); Drain(); }
    }

    private static void PopupMaterialFallbackAndSourceLifetimes(bool supported, PopupBackdropResult result)
    {
        var settings = new Settings();
        using var vm = new SettingsViewModel(CreateContext(settings: settings), settings);
        var api = new TestPopupBackdropApi { IsSupported = supported, Result = result };
        var picker = new VoiceProfileControl(api);
        using var ownerSource = AttachControl(picker, vm);
        var surface = picker.PopupSurface;
        var material = picker.Material;
        try
        {
            Click(picker.ProfileTrigger);
            var first = (HwndSource)PresentationSource.FromVisual(surface);
            var accepted = supported && result == new PopupBackdropResult(0, 0, 2);
            AssertEqual(!supported, first.UsesPerPixelOpacity, "Capability selects the source configuration before creation");
            AssertEqual(accepted, material.AttributeAccepted, "Only successful frame/readback Mica type 2 enables transparent material. Acrylic type 3 is rejected");
            AssertEqual(accepted ? (byte)0 : (byte)255, ((SolidColorBrush)surface.Background).Color.A, "Accepted Mica clears the shell. Every fallback stays explicitly opaque");
            AssertEqual(supported ? 1 : 0, api.Applied.Count, "Unsupported platforms never attempt native material");
            if (supported) AssertEqual(first.Handle, api.Applied.Single(), "Only the first popup receives the initial material request");
            surface.Resources["SolidBackgroundFillColorBaseBrush"] = Brushes.Black; Drain();
            AssertEqual(accepted ? (byte)0 : (byte)255, ((SolidColorBrush)surface.Background).Color.A, "Live theme replacement preserves the accepted/opaque decision");
            if (supported) AssertEqual((first.Handle, true), api.Chrome[^1], "Theme updates target only the live popup source with the new dark state");
            Click(picker.ProfileTrigger);
            AssertEqual(IntPtr.Zero, material.Handle, "Closed popup retires material ownership");
            var calls = api.Chrome.Count;
            surface.Resources["SolidBackgroundFillColorBaseBrush"] = Brushes.Red; Drain();
            AssertEqual(calls, api.Chrome.Count, "Retired theme callbacks cannot update stale sources");
            Click(picker.ProfileTrigger);
            var second = (HwndSource)PresentationSource.FromVisual(surface);
            AssertEqual(false, ReferenceEquals(first, second), "Reopen reacquires the newly created Popup source");
            AssertEqual(accepted, material.AttributeAccepted, "Reopen evaluates the new source independently");
            AssertEqual(supported ? 2 : 0, api.Applied.Count, "Each supported popup source receives its own material request");
            if (supported) AssertEqual(second.Handle, api.Applied[^1], "Reopen targets the fresh popup source");
            AssertEqual(false, api.Applied.Contains(ownerSource.Handle), "No fallback or application may target the owner HWND");
            surface.Resources["SolidBackgroundFillColorBaseBrush"] = Brushes.White; Drain();
            if (supported) AssertEqual((second.Handle, false), api.Chrome[^1], "Reopened theme changes target the new live source only");
            AssertEqual(false, api.Chrome.Any(call => call.Handle == ownerSource.Handle), "Native theme updates never target the owner HWND");
        }
        finally { picker.ClosePopup(); Drain(); }
    }

    internal static Task FallbackBrushLifetimeAsync(bool language) => RunOnStaThreadAsync(() =>
    {
        const string brushKey = "SolidBackgroundFillColorBaseBrush";
        var api = new TestPopupBackdropApi
        {
            IsSupported = true,
            Result = new PopupBackdropResult(unchecked((int)0x80263001), 0, 2), // DWM_E_COMPOSITIONDISABLED
        };
        var settings = new Settings();
        using var vm = new SettingsViewModel(CreateContext(settings: settings), settings);
        FrameworkElement control = language
            ? new VoiceLanguageTags(api) { Width = 160, Languages = ["en", "zh", "de", "ja", "fr", "es", "ko", "ru"] }
            : new VoiceProfileControl(api);
        using var ownerSource = AttachControl(control, vm);
        var surface = (Border)control.FindName("PopupSurface");
        var popup = (Popup)control.FindName(language ? "LanguagePopup" : "ProfilePopup");
        var trigger = (Button)control.FindName(language ? "MoreButton" : "ProfileTrigger");
        var brush = new SolidColorBrush(Colors.Black);
        surface.Resources[brushKey] = brush;
        try
        {
            AssertEqual(false, brush.IsFrozen, "First use must not inherit a previously frozen theme brush");
            Click(trigger);
            AssertEqual(true, popup.IsOpen, "Failed frame extension must leave the compiled popup open");
            var source = (HwndSource)PresentationSource.FromVisual(surface);
            AssertEqual(source.Handle, api.Applied.Single(), "The fallback belongs to the popup HWND");
            AssertEqual(brush, surface.Background, "Opaque fallback must retain the theme brush");

            // A shared theme resource may freeze while the menu is open.
            if (!brush.IsFrozen) brush.Freeze();
            AssertEqual(brush.Color, source.CompositionTarget.BackgroundColor, "Freezing preserves the opaque composition background");
            var replacement = new SolidColorBrush(Colors.White);
            surface.Resources[brushKey] = replacement;
            AssertEqual(replacement, surface.Background, "A live theme replacement must reach the fallback surface");
            AssertEqual(replacement.Color, source.CompositionTarget.BackgroundColor, "The native source tracks the replacement brush");
            AssertEqual((source.Handle, false), api.Chrome[^1], "The new light palette updates the live chrome");
            Click(trigger);
            AssertEqual(false, popup.IsOpen, "The same trigger closes the popup after a brush change");
            var calls = api.Chrome.Count;
            surface.Resources[brushKey] = Brushes.Red;
            AssertEqual(Brushes.Red, surface.Background, "Closing restores the shell's dynamic background");
            AssertEqual(calls, api.Chrome.Count, "A retired source receives no theme changes");
        }
        finally { popup.IsOpen = false; Drain(); }
    });

    private sealed class TestPopupBackdropApi : IPopupBackdropApi
    {
        public bool IsSupported { get; init; }
        internal PopupBackdropResult Result { get; init; }
        internal List<IntPtr> Applied { get; } = [];
        public PopupBackdropResult Apply(IntPtr handle, bool dark) { Applied.Add(handle); return Result; }
        internal List<(IntPtr Handle, bool Dark)> Chrome { get; } = [];
        public void UpdateChrome(IntPtr handle, bool dark) { Chrome.Add((handle, dark)); }
        public void Remove(IntPtr handle) { }
    }

    private static void Click(Button trigger)
    {
        trigger.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Drain();
    }

    private static void Drain() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

    private static HwndSource AttachControl(FrameworkElement control, SettingsViewModel vm)
    {
        var owner = new Canvas { Width = 480, Height = 580, DataContext = vm };
        SettingsLayoutSuite.ApplyTheme(owner);
        Canvas.SetLeft(control, control is VoiceLanguageTags ? 120 : 320);
        Canvas.SetTop(control, 12);
        owner.Children.Add(control);
        return Attach(owner);
    }

    private static HwndSource Attach(FrameworkElement view)
    {
        var screenDpi = VisualTreeHelper.GetDpi(new DrawingVisual());
        var source = new HwndSource(new HwndSourceParameters("Fish Audio popup material fixture")
        {
            Width = (int)Math.Ceiling(480 * screenDpi.DpiScaleX),
            Height = (int)Math.Ceiling(1600 * screenDpi.DpiScaleY),
            WindowStyle = unchecked((int)0x80000000), PositionX = 120, PositionY = 120,
        });
        source.RootVisual = view;
        SettingsLayoutSuite.Layout(view, 480);
        return source;
    }
}
