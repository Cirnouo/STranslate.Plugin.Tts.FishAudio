using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace STranslate.Plugin.Tts.FishAudio.View;

// The menu and the pointer are painted in different HWNDs. Only interrupt the
// outline where the pointer meets the edge, including on transparent Mica.
internal sealed class MenuSurface : Border
{
    private (double Left, double Right, bool Bottom)? _opening;

    public MenuSurface() => Unloaded += (_, _) => AlignPointer(null, Rect.Empty);

    internal void AlignPointer(Matrix? pointer, Rect menu)
    {
        // Store fractions of the placed width so popup and host DPI can differ.
        (double Left, double Right, bool Bottom)? next = pointer is { } matrix && menu.Width > 0
            ? ((matrix.OffsetX - menu.Left) / menu.Width,
                (matrix.OffsetX + PopupViewport.PointerWidth - menu.Left) / menu.Width, matrix.M22 < 0)
            : null;
        if (_opening == next) return;
        _opening = next;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_opening is not { } tip || RenderSize.Width == 0 || RenderSize.Height == 0)
        {
            base.OnRender(dc);
            return;
        }

        var height = Math.Min(RenderSize.Height, 1 + (tip.Bottom ? BorderThickness.Bottom : BorderThickness.Top));
        var seam = new Rect(tip.Left * RenderSize.Width, tip.Bottom ? RenderSize.Height - height : 0,
            (tip.Right - tip.Left) * RenderSize.Width, height);
        var clip = new GeometryGroup { FillRule = FillRule.EvenOdd };
        clip.Children.Add(new RectangleGeometry(new Rect(RenderSize)));
        clip.Children.Add(new RectangleGeometry(seam));
        dc.PushClip(clip);
        base.OnRender(dc);
        dc.Pop();
        dc.DrawRectangle(Background, null, seam);
    }
}
