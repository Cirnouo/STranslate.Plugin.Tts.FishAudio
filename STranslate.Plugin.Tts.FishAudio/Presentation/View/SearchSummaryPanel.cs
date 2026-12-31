using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace STranslate.Plugin.Tts.FishAudio.View;

// Measure the published count and actions first. Their localized width, rather
// than a language count or a fixed breakpoint, determines which chips fit.
public sealed class SearchSummaryPanel : Panel
{
    private bool _stack;
    private double _inlineWidth;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (InternalChildren.Count != 2) return default;
        var chips = (SearchFilterChips)InternalChildren[0];
        var actions = InternalChildren[1];
        actions.Measure(availableSize);
        var gap = actions.DesiredSize.Width == 0 ? 0 : availableSize.Width <= 350 ? 3 : 7;
        _inlineWidth = Math.Max(0, availableSize.Width - actions.DesiredSize.Width - gap);
        chips.SetInlineWidth(_inlineWidth, availableSize.Width <= 350);
        _stack = chips.Visibility == Visibility.Visible && actions.Visibility == Visibility.Visible
            && (chips.IsExpanded && availableSize.Width <= 450 || _inlineWidth < SearchChipPanel.MinimumOverflowWidth);
        chips.Measure(new Size(_stack ? availableSize.Width : _inlineWidth, double.PositiveInfinity));
        if (_stack && !chips.IsExpanded && _inlineWidth >= SearchChipPanel.MinimumOverflowWidth)
        {
            // Removing the last overflow item can close the disclosure during measurement.
            _stack = false;
            chips.Measure(new Size(_inlineWidth, double.PositiveInfinity));
        }

        var left = chips.DesiredSize;
        var right = actions.DesiredSize;
        return _stack
            ? new Size(Math.Max(left.Width, right.Width), left.Height + 4 + right.Height)
            : new Size(left.Width + (left.Width > 0 ? gap : 0) + right.Width, Math.Max(left.Height, right.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (InternalChildren.Count != 2) return finalSize;
        var chips = InternalChildren[0];
        var actions = InternalChildren[1];
        var left = chips.DesiredSize;
        var right = actions.DesiredSize;
        var top = _stack ? 0 : Math.Max(0, (right.Height - left.Height) / 2);
        chips.Arrange(new Rect(0, top, _stack ? finalSize.Width : Math.Min(_inlineWidth, finalSize.Width), left.Height));
        actions.Arrange(new Rect(Math.Max(0, finalSize.Width - right.Width), _stack ? left.Height + 4 : 0,
            Math.Min(right.Width, finalSize.Width), right.Height));
        return finalSize;
    }
}

public sealed class SearchChipPanel : Panel
{
    internal const double MinimumOverflowWidth = 34;
    private const int MaximumInlineCount = 3;
    private double _inlineWidth = double.PositiveInfinity;
    private bool _compact;
    private double Gap => _compact ? 3 : 5;

    internal void SetInlineWidth(double width, bool compact)
    {
        if (width == _inlineWidth && compact == _compact) return;
        _inlineWidth = width;
        _compact = compact;
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (InternalChildren.Count == 0) return default;
        // The final child is the permanent overflow toggle. Hidden children remain
        // measurable on resize but cannot take keyboard focus or receive input.
        var more = (ToggleButton)InternalChildren[InternalChildren.Count - 1];
        var count = InternalChildren.Count - 1;
        var width = Math.Min(_inlineWidth, availableSize.Width);
        var remaining = width;
        var visible = 0;
        var padding = new Thickness(_compact ? 4 : 7, 2, _compact ? 4 : 7, 2);
        for (var i = 0; i < count; i++)
        {
            var chip = (Button)InternalChildren[i];
            if (chip.Padding != padding) chip.Padding = padding;
            chip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (i != visible || visible == MaximumInlineCount) continue;

            var rest = count - i - 1;
            var reserved = rest == 0 ? 0 : Gap + OverflowWidth(rest);
            if (remaining < chip.DesiredSize.Width + reserved) continue;
            visible++;
            remaining -= chip.DesiredSize.Width + Gap;
        }

        var hidden = count - visible;
        var expanded = hidden > 0 && more.IsChecked == true;
        if (hidden == 0 && more.IsChecked == true) more.IsChecked = false;
        more.Visibility = hidden > 0 ? Visibility.Visible : Visibility.Hidden;
        if (hidden > 0)
        {
            var action = expanded ? "CollapseFilters" : "ShowMoreFilters";
            var caption = TryFindResource("STranslate_Plugin_Tts_FishAudio_Search_" + action) as string ?? "";
            var text = expanded ? caption : $"+{hidden}";
            if (!Equals(more.Content, text)) more.Content = text;
            var help = expanded ? caption : string.Format(caption, hidden);
            if (!Equals(more.ToolTip, help)) more.ToolTip = help;
            var buttonWidth = expanded ? double.NaN : OverflowWidth(hidden);
            if (!more.Width.Equals(buttonWidth)) more.Width = buttonWidth;
            more.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        }

        for (var i = 0; i < count; i++)
        {
            var chip = InternalChildren[i];
            chip.Visibility = expanded || i < visible ? Visibility.Visible : Visibility.Hidden;
            if (expanded && chip.DesiredSize.Width > availableSize.Width)
                chip.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        }
        return Layout(availableSize.Width, arrange: false);
    }

    private static double OverflowWidth(int hidden) => hidden > 9 ? 42 : MinimumOverflowWidth;

    protected override Size ArrangeOverride(Size finalSize)
    {
        Layout(finalSize.Width, arrange: true);
        return finalSize;
    }

    private Size Layout(double width, bool arrange)
    {
        double x = 0, y = 0, used = 0, lineHeight = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility != Visibility.Visible) continue;
            var size = child.DesiredSize;
            if (x > 0 && x + size.Width > width)
            {
                x = 0;
                y += lineHeight + 4;
                lineHeight = 0;
            }
            if (arrange) child.Arrange(new Rect(x, y, size.Width, size.Height));
            x += size.Width;
            used = Math.Max(used, x);
            lineHeight = Math.Max(lineHeight, size.Height);
            x += Gap;
        }
        return new Size(used, y + lineHeight);
    }
}
