using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace STranslate.Plugin.Tts.FishAudio.View;

/// <summary>A native slider that normalizes signed zero and owns its drag tooltip.</summary>
public sealed class NumericSlider : Slider
{
    private Thumb? _draggingThumb;

    static NumericSlider()
    {
        var nativeCoerce = ValueProperty.GetMetadata(typeof(Slider)).CoerceValueCallback;
        ValueProperty.OverrideMetadata(typeof(NumericSlider), new FrameworkPropertyMetadata(0d, null, (sender, value) =>
        {
            var bounded = nativeCoerce?.Invoke(sender, value) ?? value;
            var slider = (NumericSlider)sender;
            // Canonicalize before WPF compares dependency-property values:
            // +0 and -0 compare equal. All four controls use hundredths even
            // before their XAML tooltip properties have been initialized.
            return slider.Minimum <= 0 && slider.Maximum >= 0
                && bounded is double numeric && numeric is > -.005 and < .005
                && Configuration.SettingsNormalizer.RoundToPrecision((decimal)numeric, 2) == 0d
                ? 0d : bounded;
        }));
    }

    public NumericSlider()
    {
        // Implicit styles use the exact runtime type; retain the host's Slider
        // style, including dynamic theme changes, for this narrow subclass.
        SetResourceReference(StyleProperty, typeof(Slider));
        Unloaded += (_, _) => CloseDragToolTip();
    }

    protected override void OnThumbDragStarted(DragStartedEventArgs args)
    {
        _draggingThumb = args.OriginalSource as Thumb;
        base.OnThumbDragStarted(args);
        if (_draggingThumb?.ToolTip is ToolTip toolTip) toolTip.PlacementTarget = _draggingThumb;
    }

    protected override void OnThumbDragCompleted(DragCompletedEventArgs args)
    {
        base.OnThumbDragCompleted(args);
        _draggingThumb = null;
    }

    public override void OnApplyTemplate()
    {
        CloseDragToolTip();
        base.OnApplyTemplate();
    }

    private void CloseDragToolTip()
    {
        if (_draggingThumb is not { } thumb) return;
        _draggingThumb = null;
        base.OnThumbDragCompleted(new DragCompletedEventArgs(0, 0, true) { Source = thumb });
    }
}
