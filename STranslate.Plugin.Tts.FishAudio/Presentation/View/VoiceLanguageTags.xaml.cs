using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using STranslate.Plugin.Tts.FishAudio.Configuration;

namespace STranslate.Plugin.Tts.FishAudio.View;

public partial class VoiceLanguageTags : UserControl
{
    public static readonly DependencyProperty LanguagesProperty = DependencyProperty.Register(nameof(Languages),
        typeof(IReadOnlyList<string>), typeof(VoiceLanguageTags), new PropertyMetadata(null, LanguagesChanged));
    public static readonly DependencyProperty UiLocaleProperty = DependencyProperty.Register(nameof(UiLocale),
        typeof(string), typeof(VoiceLanguageTags), new PropertyMetadata("en", PresentationChanged));
    private static readonly DependencyProperty MoreCaptionProperty = DependencyProperty.Register("MoreCaption",
        typeof(string), typeof(VoiceLanguageTags), new PropertyMetadata("", PresentationChanged));
    private readonly PillOverflowPopup _overflow;
    internal PopupMaterial Material => _overflow.Material;
    private IReadOnlyList<string> _codes = Array.Empty<string>();
    private VoiceLanguageLabel[] _labels = [];
    private ContentControl[] _inlinePills = [];
    private double[]? _naturalWidths;
    private int _inlineCount = -1;

    public IReadOnlyList<string>? Languages
    {
        get => (IReadOnlyList<string>?)GetValue(LanguagesProperty);
        set => SetValue(LanguagesProperty, value);
    }
    public string UiLocale
    {
        get => (string)GetValue(UiLocaleProperty);
        set => SetValue(UiLocaleProperty, value);
    }
    internal bool IsPopupOpen => LanguagePopup.IsOpen;

    public VoiceLanguageTags() : this(null) { }

    internal VoiceLanguageTags(IPopupBackdropApi? backdropApi)
    {
        InitializeComponent();
        _overflow = new PillOverflowPopup(this, MoreButton, LanguagePopup, PopupSurface, PopupScroll, RemainingCount,
            "STranslate_Plugin_Tts_FishAudio_Languages_More", () => _inlineCount >= 1 && _codes.Count > _inlineCount, backdropApi);
        SetResourceReference(UiLocaleProperty, "STranslate_Plugin_Tts_FishAudio_Languages_UiLocale");
        SetResourceReference(MoreCaptionProperty, "STranslate_Plugin_Tts_FishAudio_Languages_More");
        RefreshPresentation();
    }

    private static void LanguagesChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var control = (VoiceLanguageTags)sender;
        control.ClosePopup();
        control.RefreshPresentation();
    }
    private static void PresentationChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((VoiceLanguageTags)sender).RefreshPresentation();

    private void RefreshPresentation()
    {
        if (InlinePanel is null) return;
        _codes = VoiceLanguageMetadata.Normalize(Languages);
        Visibility = _codes.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        InlinePanel.Children.Clear();
        PopupPanel.Children.Clear();
        var locale = UiLocale;
        try { _ = CultureInfo.GetCultureInfo(locale); }
        catch (CultureNotFoundException) { locale = "en"; }
        _labels = _codes.Select(code => VoiceLanguagePresentation.Describe(code, locale)).ToArray();
        _inlinePills = _labels.Select(label => CreatePill(label, "LanguagePill")).ToArray();
        _naturalWidths = null;
        _inlineCount = -1;
        foreach (var pill in _inlinePills) InlinePanel.Children.Add(pill);
        InlinePanel.Children.Add(MoreButton);
        if (_codes.Count == 0)
        {
            MoreCountLabel.Text = "+0";
            MoreButton.Visibility = Visibility.Collapsed;
            RemainingCount.Text = "0";
            _inlineCount = 0;
        }
        InvalidateMeasure();
    }

    private ContentControl CreatePill(VoiceLanguageLabel label, string template)
    {
        var pill = new ContentControl
        {
            Content = label,
            ContentTemplate = (DataTemplate)Resources[template],
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Focusable = false,
            ToolTip = $"{label.Name} ({label.Code})",
        };
        System.Windows.Automation.AutomationProperties.SetName(pill, $"{label.Name} ({label.Code})");
        return pill;
    }

    protected override Size MeasureOverride(Size constraint)
    {
        if (InlinePanel is not null && _codes.Count != 0) FitInlinePrefix(constraint.Width);
        return base.MeasureOverride(constraint);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _naturalWidths = null;
        InvalidateMeasure();
        _overflow.Reposition();
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs args)
    {
        base.OnPropertyChanged(args);
        if (args.Property == FontFamilyProperty || args.Property == FontWeightProperty
            || args.Property == FontStyleProperty || args.Property == FontStretchProperty)
        {
            _naturalWidths = null;
            InvalidateMeasure();
        }
    }

    private void FitInlinePrefix(double width)
    {
        if (_naturalWidths is null)
        {
            _naturalWidths = new double[_inlinePills.Length];
            for (var index = 0; index < _inlinePills.Length; index++)
            {
                var pill = _inlinePills[index];
                pill.Visibility = Visibility.Visible;
                pill.Width = double.NaN;
                pill.Margin = new Thickness();
                pill.Measure(new Size(double.PositiveInfinity, 20.5));
                // Round the complete capsule outward to a device pixel. Subtracting
                // its 32-DIP chrome from an exact fractional desired width can leave
                // the text viewport a floating-point fraction below its full advance,
                // causing WPF to draw an ellipsis despite the measured fit.
                var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
                _naturalWidths[index] = Math.BitIncrement(Math.Ceiling(pill.DesiredSize.Width * scale) / scale);
            }
        }
        var prefix = new double[_naturalWidths.Length + 1];
        for (var index = 0; index < _naturalWidths.Length; index++) prefix[index + 1] = prefix[index] + _naturalWidths[index];
        var count = _codes.Count;
        var overflowWidth = 0d;
        var found = false;
        for (; count >= 1; count--)
        {
            overflowWidth = _overflow.MeasureOverflow(_codes.Count - count);
            var needed = prefix[count] + 4 * (count - 1) + (overflowWidth > 0 ? 4 + overflowWidth : 0);
            if (needed <= width || Math.Abs(needed - width) < .0000001) { found = true; break; }
        }
        if (!found)
        {
            count = 1;
            overflowWidth = _overflow.MeasureOverflow(_codes.Count - 1);
        }
        for (var index = 0; index < _inlinePills.Length; index++)
        {
            var pill = _inlinePills[index];
            pill.Visibility = index < count ? Visibility.Visible : Visibility.Collapsed;
            pill.Width = index == 0 && !found
                ? Math.Max(0, width - (overflowWidth > 0 ? overflowWidth + 4 : 0)) : _naturalWidths[index];
            pill.Margin = new Thickness(0, 0, index < count - 1 || overflowWidth > 0 ? 4 : 0, 0);
        }
        var remaining = _codes.Count - count;
        MoreCountLabel.Text = $"+{remaining}";
        MoreButton.Visibility = remaining > 0 ? Visibility.Visible : Visibility.Collapsed;
        var caption = (string)GetValue(MoreCaptionProperty);
        System.Windows.Automation.AutomationProperties.SetName(MoreButton, $"{caption} +{remaining}");
        MoreButton.ToolTip = $"{caption} +{remaining}";
        RemainingCount.Text = remaining.ToString(CultureInfo.InvariantCulture);
        if (_inlineCount != count)
        {
            _inlineCount = count;
            PopupPanel.Children.Clear();
            foreach (var label in _labels.Skip(count)) PopupPanel.Children.Add(CreatePill(label, "PopupLanguagePill"));
            if (remaining == 0) ClosePopup();
            else if (IsPopupOpen) _overflow.Reposition();
        }
    }

    internal void OpenPopup() => _overflow.OpenPopup();
    internal void ClosePopup(bool returnFocus = false) => _overflow.ClosePopup(returnFocus);

    internal static Rect MonitorWorkArea(Point point)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        var monitor = MonitorFromPoint(new NativePoint { X = (int)point.X, Y = (int)point.Y }, 2);
        if (GetMonitorInfo(monitor, ref info))
            return new Rect(info.Work.Left, info.Work.Top, info.Work.Right - info.Work.Left, info.Work.Bottom - info.Work.Top);
        var dpi = VisualTreeHelper.GetDpi(new DrawingVisual());
        var work = SystemParameters.WorkArea;
        return new Rect(work.X * dpi.DpiScaleX, work.Y * dpi.DpiScaleY, work.Width * dpi.DpiScaleX, work.Height * dpi.DpiScaleY);
    }
    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public uint Flags; }
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(NativePoint point, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
