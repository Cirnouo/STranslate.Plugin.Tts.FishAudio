using System.Windows;
using System.Windows.Controls;

namespace STranslate.Plugin.Tts.FishAudio.View;

// Measure the published count and actions first. Their localized width, rather
// than a language count or a fixed breakpoint, determines which chips fit.
public sealed class SearchSummaryPanel : Panel
{
    private double _inlineWidth;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (InternalChildren.Count != 2) return default;
        var chips = InternalChildren[0];
        var actions = InternalChildren[1];
        actions.Measure(availableSize);
        var gap = actions.DesiredSize.Width == 0 ? 0 : availableSize.Width <= 350 ? 3 : 7;
        _inlineWidth = Math.Max(0, availableSize.Width - actions.DesiredSize.Width - gap);
        chips.Measure(new Size(_inlineWidth, availableSize.Height));
        // A localized total can consume even the last +N target. Keep the
        // complete trigger reachable and let the count take the remaining space.
        if (chips is SearchFilterChips { Visibility: Visibility.Visible } filters && filters.OverflowOnlyWidth > _inlineWidth)
        {
            _inlineWidth = Math.Min(filters.OverflowOnlyWidth, availableSize.Width);
            actions.Measure(new Size(Math.Max(0, availableSize.Width - gap - _inlineWidth), availableSize.Height));
            chips.Measure(new Size(_inlineWidth, availableSize.Height));
        }
        var left = chips.DesiredSize;
        var right = actions.DesiredSize;
        return new Size(left.Width + (left.Width > 0 ? gap : 0) + right.Width, Math.Max(left.Height, right.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (InternalChildren.Count != 2) return finalSize;
        var chips = InternalChildren[0];
        var actions = InternalChildren[1];
        var left = chips.DesiredSize;
        var right = actions.DesiredSize;
        chips.Arrange(new Rect(0, Math.Max(0, (finalSize.Height - left.Height) / 2),
            Math.Min(_inlineWidth, finalSize.Width), left.Height));
        // Without chips, the count starts at the left edge while Clear and Fold stay docked right.
        var actionWidth = chips.Visibility == Visibility.Collapsed ? finalSize.Width : Math.Min(right.Width, finalSize.Width);
        actions.Arrange(new Rect(finalSize.Width - actionWidth, Math.Max(0, (finalSize.Height - right.Height) / 2),
            actionWidth, right.Height));
        return finalSize;
    }
}
