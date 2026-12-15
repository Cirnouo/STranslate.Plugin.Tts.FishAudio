using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace STranslate.Plugin.Tts.FishAudio.View;

/// <summary>Measures a one-line preview without changing the description used by the tooltip.</summary>
public sealed class VoiceDescriptionLine : Decorator
{
    private const string Suffix = "···";

    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(
        nameof(Description), typeof(string), typeof(VoiceDescriptionLine),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public string? Description
    {
        get => (string?)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    protected override Size MeasureOverride(Size constraint)
    {
        if (Child is TextBlock text)
            text.Text = Preview(text, constraint.Width);
        return base.MeasureOverride(constraint);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        InvalidateMeasure();
    }

    private string Preview(TextBlock text, double width)
    {
        var trimmed = Description.AsSpan().Trim();
        if (trimmed.IsEmpty || width <= 0) return string.Empty;

        // Trimming the whole input first excludes blank leading and trailing lines.
        var newline = trimmed.IndexOfAny("\r\n\v\f\u0085\u2028\u2029");
        var first = (newline < 0 ? trimmed : trimmed[..newline].TrimEnd()).ToString();
        var typeface = new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch);
        var culture = text.Language.GetEquivalentCulture();
        var formatting = TextOptions.GetTextFormattingMode(text);
        var pixelsPerDip = VisualTreeHelper.GetDpi(text).PixelsPerDip;
        bool Fits(string candidate) => double.IsPositiveInfinity(width)
            || new FormattedText(candidate, culture, text.FlowDirection, typeface, text.FontSize,
                text.Foreground, null, formatting, pixelsPerDip).WidthIncludingTrailingWhitespace <= width;

        // Bound shaping work to the visible prefix, even for very long provider text.
        var starts = StringInfo.ParseCombiningCharacters(first);
        var upper = Math.Min(32, starts.Length);
        while (upper < starts.Length && Fits(first[..starts[upper]]))
            upper = Math.Min(upper * 2, starts.Length);
        if (upper == starts.Length && newline < 0 && Fits(first)) return first;
        if (!Fits(Suffix)) return string.Empty;

        string WithSuffix(int count)
        {
            var end = count == starts.Length ? first.Length : starts[count];
            var prefix = first.AsSpan(0, end).TrimEnd();
            while (!prefix.IsEmpty && prefix[^1] is '·' or '…')
                prefix = prefix[..^1].TrimEnd();
            return string.Concat(prefix, Suffix);
        }

        var lower = 0;
        while (lower < upper)
        {
            var middle = lower + (upper - lower + 1) / 2;
            if (Fits(WithSuffix(middle))) lower = middle;
            else upper = middle - 1;
        }
        return WithSuffix(lower);
    }
}
