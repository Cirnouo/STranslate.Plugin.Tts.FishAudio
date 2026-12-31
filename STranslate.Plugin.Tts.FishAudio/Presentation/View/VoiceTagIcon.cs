using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using STranslate.Plugin.Tts.FishAudio.Configuration;

namespace STranslate.Plugin.Tts.FishAudio.View;

/// <summary>Draws an explicit provider tag at card or filter size without depending on a symbol font.</summary>
public sealed class VoiceTagIcon : FrameworkElement
{
    private static readonly Geometry Male = Shape("M15,14.4 A5.8,5.8 0 1 1 3.4,14.4 A5.8,5.8 0 1 1 15,14.4 M13.3,10.3 L20.3,3.3 M14.5,3.3 H20.3 V9.1");
    private static readonly Geometry Female = Shape("M17.6,8.4 A5.6,5.6 0 1 1 6.4,8.4 A5.6,5.6 0 1 1 17.6,8.4 M12,14 V21.4 M8.5,18.2 H15.5");
    private static readonly Pen MaleLight = Ink(0x14, 0x75, 0xd3);
    private static readonly Pen MaleDark = Ink(0x67, 0xbd, 0xff);
    private static readonly Pen FemaleLight = Ink(0xd9, 0x3b, 0x83);
    private static readonly Pen FemaleDark = Ink(0xff, 0x87, 0xbb);

    private static readonly DependencyProperty ThemeBrushProperty = DependencyProperty.Register(
        "ThemeBrush", typeof(Brush), typeof(VoiceTagIcon), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty VoiceTagProperty = DependencyProperty.Register(
        nameof(VoiceTag), typeof(string), typeof(VoiceTagIcon), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, TagChanged));

    public string? VoiceTag { get => (string?)GetValue(VoiceTagProperty); set => SetValue(VoiceTagProperty, value); }

    public VoiceTagIcon()
    {
        Visibility = Visibility.Collapsed;
        SetResourceReference(ThemeBrushProperty, "SolidBackgroundFillColorBaseBrush");
    }

    private static void TagChanged(DependencyObject owner, DependencyPropertyChangedEventArgs args)
    {
        var icon = (VoiceTagIcon)owner;
        if (args.NewValue is not (VoiceTagMetadata.Male or VoiceTagMetadata.Female))
        {
            icon.Visibility = Visibility.Collapsed;
            icon.ClearValue(ToolTipProperty);
            icon.ClearValue(AutomationProperties.NameProperty);
            return;
        }

        var key = args.NewValue is VoiceTagMetadata.Male
            ? "STranslate_Plugin_Tts_FishAudio_Search_MaleHint"
            : "STranslate_Plugin_Tts_FishAudio_Search_FemaleHint";
        icon.SetResourceReference(ToolTipProperty, key);
        icon.SetResourceReference(AutomationProperties.NameProperty, key);
        icon.Visibility = Visibility.Visible;
    }

    // The marker inside a copy button is informational. Filter controls disable
    // hit testing on their own markers so presses still reach the radio or chip.
    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e) => e.Handled = true;

    protected override void OnRender(DrawingContext context)
    {
        if (VoiceTag is not (VoiceTagMetadata.Male or VoiceTagMetadata.Female)) return;
        var dark = GetValue(ThemeBrushProperty) is SolidColorBrush brush
            && brush.Color.R + brush.Color.G + brush.Color.B < 384;
        var male = VoiceTag == VoiceTagMetadata.Male;
        var pen = male ? (dark ? MaleDark : MaleLight) : (dark ? FemaleDark : FemaleLight);
        context.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        context.PushTransform(new ScaleTransform(RenderSize.Width / 24, RenderSize.Height / 24));
        context.DrawGeometry(null, pen, male ? Male : Female);
        context.Pop();
    }

    private static Geometry Shape(string data)
    {
        var geometry = Geometry.Parse(data);
        geometry.Freeze();
        return geometry;
    }

    private static Pen Ink(byte red, byte green, byte blue)
    {
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(red, green, blue)), 2.2)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
        };
        pen.Freeze();
        return pen;
    }
}
