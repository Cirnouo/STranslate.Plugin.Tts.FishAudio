using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FishAudioReadme;

internal static class Artwork
{
    // Double-resolution export. Every measurement used for clipping is a WPF DIP.
    internal static BitmapSource Draw(Size size, Action<DrawingContext> paint)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) paint(dc);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(size.Width * 2), (int)Math.Ceiling(size.Height * 2),
            192, 192, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    internal static void Paint(this DrawingContext dc, Visual source, Rect crop, Rect target)
    {
        if (crop.IsEmpty || crop.Width <= 0 || crop.Height <= 0) throw new InvalidDataException();
        var brush = new VisualBrush(source) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = crop };
        dc.DrawRectangle(brush, null, target);
    }

    internal static BitmapSource Menu(Border popup)
    {
        var bounds = new Rect(popup.RenderSize);
        var radius = popup.CornerRadius.TopLeft;
        // A native Mica backdrop is composed outside WPF and absent from a VisualBrush.
        // Supply the theme's base fill behind the menu without changing the live control.
        var fill = (Brush)popup.FindResource("SolidBackgroundFillColorBaseBrush");
        return Draw(bounds.Size, dc =>
        {
            dc.DrawRoundedRectangle(fill, null, bounds, radius, radius);
            dc.Paint(popup, bounds, bounds);
        });
    }

    internal static BitmapSource Section(FrameworkElement view, Rect crop, Brush background,
        BitmapSource? popup = null, Rect placement = default)
    {
        const double inset = 18;
        var size = new Size(crop.Width + 2 * inset, crop.Height + 2 * inset);
        return Draw(size, dc =>
        {
            dc.DrawRoundedRectangle(background, null, new Rect(size), 14, 14);
            dc.Paint(view, crop, new Rect(inset, inset, crop.Width, crop.Height));
            if (popup is null) return;
            placement.Offset(inset - crop.X, inset - crop.Y);
            dc.DrawImage(popup, placement);
        });
    }

    internal static BitmapSource Detail(Brush background, Action<DrawingContext> content) =>
        Draw(new Size(318, 150), dc =>
        {
            var clip = new RectangleGeometry(new Rect(0, 0, 318, 150), 9, 9);
            dc.PushClip(clip);
            dc.DrawGeometry(background, null, clip);
            content(dc);
            dc.Pop();
        });

    internal static BitmapSource Discover(BitmapSource light, BitmapSource dark, bool narrow, bool night)
    {
        var size = narrow ? new Size(678, 686) : new Size(900, 650);
        if (dark.PixelWidth != light.PixelWidth || dark.PixelHeight != light.PixelHeight)
            throw new InvalidDataException();
        var scale = Math.Min(size.Width * (narrow ? .945 : .65) / light.Width, (size.Height - 42) / light.Height);
        var w = light.Width * scale;
        var h = light.Height * scale;
        var x = (size.Width - w) / 2;
        var y = (size.Height - h) / 2;
        var frame = new Rect(x, y, w, h);
        return Draw(size, dc =>
        {
            var stage = new Rect(size);
            dc.PushClip(new RectangleGeometry(stage, 16, 16));
            PaintBackdrop();
            var shadow = new SolidColorBrush(night ? Color.FromArgb(5, 18, 18, 17) : Color.FromArgb(5, 18, 24, 39));
            for (var spread = 22; spread > 0; spread--)
            {
                var layer = Rect.Inflate(frame, spread, spread);
                layer.Offset(0, 9);
                dc.DrawRoundedRectangle(shadow, null, layer, 16 + spread, 16 + spread);
            }
            dc.PushClip(new RectangleGeometry(frame, 16, 16));
            dc.DrawImage(light, frame);
            var left = new StreamGeometry();
            using (var cut = left.Open())
            {
                cut.BeginFigure(frame.TopLeft, true, true);
                cut.PolyLineTo([new Point(x + w * .46, y), new Point(x + w * .63, y + h), frame.BottomLeft], false, false);
            }
            dc.PushClip(left);
            dc.DrawImage(dark, frame);
            dc.Pop();
            dc.Pop();
            dc.Pop();

            void PaintBackdrop()
            {
                Color Tone(byte red, byte green, byte blue)
                {
                    if (!night) return Color.FromRgb(red, green, blue);
                    var gray = .2126 * red + .7152 * green + .0722 * blue;
                    byte Channel(byte value, byte neutral)
                    {
                        var muted = gray + .78 * (value - gray);
                        return (byte)Math.Round(neutral + .87 * (muted - neutral));
                    }
                    return Color.FromRgb(Channel(red, 42), Channel(green, 40), Channel(blue, 37));
                }

                dc.DrawRectangle(new LinearGradientBrush(Tone(250, 219, 198), Tone(177, 205, 235), 32), null, stage);
                Glow(.1, 0, .67, .72, Tone(255, 239, 201));
                Glow(.58, .2, .62, .67, Tone(255, 222, 214));
                Glow(1, .36, .58, .63, Tone(233, 246, 255));
                Glow(0, 1, .63, .85, Tone(187, 193, 227));
                Glow(.9, 1.1, .61, .65, Tone(173, 192, 224));
            }

            void Glow(double cx, double cy, double rx, double ry, Color color)
            {
                var brush = new RadialGradientBrush(color, Color.FromArgb(0, color.R, color.G, color.B))
                {
                    Center = new Point(cx, cy), GradientOrigin = new Point(cx, cy), RadiusX = rx, RadiusY = ry
                };
                dc.DrawRectangle(brush, null, stage);
            }
        });
    }
}
