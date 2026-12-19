using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using KanbanForOne.Models;

namespace KanbanForOne.Controls;

internal sealed class DragGhostAdorner : Adorner
{
    private readonly DrawingVisual _ghost;
    private readonly TranslateTransform _offset = new();
    private readonly Point _cursorOffset;

    public DragGhostAdorner(UIElement adornedElement, FrameworkElement sourceElement, Point cursorOffset, bool isSticker = false)
        : base(adornedElement)
    {
        IsHitTestVisible = false;
        _cursorOffset = cursorOffset;

        // The drag loop only moves this visual. It holds no live references to a
        // virtualized row, whose content or data context may change during a drag.
        var size = sourceElement.RenderSize;
        _ghost = new DrawingVisual { Opacity = isSticker ? 0.96 : 1 };
        using (var dc = _ghost.RenderOpen())
        {
            // Archive notes also use isSticker=false. Keep both note styles on their original path.
            if (!isSticker && sourceElement is Border { DataContext: TaskItem, BorderBrush: SolidColorBrush outline } card)
                DrawTaskEdge(dc, size, card.CornerRadius.TopLeft, outline.Color);
            else
                DrawShadow(dc, size, isSticker);
            DrawSnapshot(dc, sourceElement, size, isSticker);
        }
        _ghost.Transform = CreatePickupTransform(size, cursorOffset, isSticker);
        AddVisualChild(_ghost);
    }

    protected override int VisualChildrenCount => _ghost is null ? 0 : 1;

    protected override Visual GetVisualChild(int index) =>
        index == 0 && _ghost is not null ? _ghost : throw new ArgumentOutOfRangeException(nameof(index));

    public void UpdatePositionFromScreen(Point screenPosition)
    {
        // The final GiveFeedback can arrive after the source has left the window.
        if (PresentationSource.FromVisual(AdornedElement) is null) return;
        var position = AdornedElement.PointFromScreen(screenPosition);
        var left = position.X - _cursorOffset.X;
        var top = position.Y - _cursorOffset.Y;
        if (_offset.X != left) _offset.X = left;
        if (_offset.Y != top) _offset.Y = top;
    }

    public static bool TryGetCursorScreenPosition(out Point screenPosition)
    {
        if (GetCursorPos(out var point))
        {
            screenPosition = new Point(point.X, point.Y);
            return true;
        }

        screenPosition = default;
        return false;
    }

    private Transform CreatePickupTransform(Size size, Point grip, bool isSticker)
    {
        if (!SystemParameters.ClientAreaAnimation) return _offset;

        // The free side hangs slightly lower. The pivot stays exactly under the
        // pointer, even when lifting from a corner or crossing a column boundary.
        var balance = Math.Clamp(1 - 2 * grip.X / Math.Max(1, size.Width), -1, 1);
        var angle = isSticker ? (balance > 0 ? 2.4 : -2.4) : 1.6 * balance;
        var factor = isSticker ? 1.035 : 1.024;
        var lift = new ScaleTransform(factor, factor, grip.X, grip.Y);
        var tilt = new RotateTransform(angle, grip.X, grip.Y);
        var duration = TimeSpan.FromMilliseconds(isSticker ? 145 : 155);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var scale = new DoubleAnimation(1, factor, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
        lift.BeginAnimation(ScaleTransform.ScaleXProperty, scale);
        lift.BeginAnimation(ScaleTransform.ScaleYProperty, scale);
        tilt.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(0, angle, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        return new TransformGroup { Children = { lift, tilt, _offset } };
    }

    private static void DrawSnapshot(DrawingContext dc, FrameworkElement source, Size size, bool isSticker)
    {
        var dpi = VisualTreeHelper.GetDpi(source);
        // The sticker's tape extends above its layout slot. Include it in the
        // snapshot without changing the grip relative to the paper.
        var tape = isSticker ? Math.Ceiling(18 * dpi.DpiScaleY) : 0;
        var width = Math.Max(1, (int)Math.Ceiling(size.Width * dpi.DpiScaleX));
        var height = Math.Max(1, (int)(Math.Ceiling(size.Height * dpi.DpiScaleY) + tape));
        var bitmap = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        if (isSticker)
        {
            var paper = new DrawingVisual();
            var brush = new VisualBrush
            {
                AutoLayoutContent = false,
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(0, -tape / dpi.DpiScaleY, bitmap.Width, bitmap.Height),
                Visual = source
            };
            using (var content = paper.RenderOpen())
                content.DrawRectangle(brush, null, new Rect(0, 0, bitmap.Width, bitmap.Height));
            bitmap.Render(paper);
            brush.Visual = null;
        }
        else
        {
            bitmap.Render(source);
        }

        bitmap.Freeze();
        dc.DrawImage(bitmap, new Rect(0, -tape / dpi.DpiScaleY, bitmap.Width, bitmap.Height));
    }

    private static void DrawTaskEdge(DrawingContext dc, Size size, double radius, Color color)
    {
        // Two flat silhouettes keep the paper edge crisp at any display scale.
        // Copy the current color so the ghost has no binding to the recycled card.
        var shadow = new SolidColorBrush(Color.FromArgb(28, 23, 40, 60));
        var edge = new SolidColorBrush(color);
        shadow.Freeze();
        edge.Freeze();
        dc.DrawRoundedRectangle(shadow, null, new Rect(new Point(3, 5), size), radius, radius);
        dc.DrawRoundedRectangle(edge, null, new Rect(new Point(1, 2), size), radius, radius);
    }

    private static void DrawShadow(DrawingContext dc, Size size, bool isSticker)
    {
        // Bake just the soft silhouette once at low resolution. No live blur,
        // no text in the effect pass, and no DPI-dependent blur cost.
        const int padding = 36;
        const int stride = 3;
        var shadow = new DrawingVisual
        {
            Effect = new BlurEffect
            {
                Radius = isSticker ? 23 : 20,
                KernelType = KernelType.Gaussian,
                RenderingBias = RenderingBias.Performance
            }
        };
        var ink = new SolidColorBrush(Color.FromArgb(62, 10, 23, 43));
        var radius = isSticker ? 7 : 14;
        var depth = isSticker ? 11 : 8;
        using (var content = shadow.RenderOpen())
            content.DrawRoundedRectangle(ink, null, new Rect(padding, padding + depth, size.Width, size.Height), radius, radius);
        var bitmap = new RenderTargetBitmap(
            (int)Math.Ceiling((size.Width + 2 * padding) / stride),
            (int)Math.Ceiling((size.Height + 2 * padding) / stride),
            96d / stride, 96d / stride, PixelFormats.Pbgra32);
        bitmap.Render(shadow);
        bitmap.Freeze();
        dc.DrawImage(bitmap, new Rect(-padding, -padding, bitmap.Width, bitmap.Height));
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out CursorPoint point);

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorPoint
    {
        public int X;
        public int Y;
    }
}
