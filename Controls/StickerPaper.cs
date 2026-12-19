using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using KanbanForOne.Converters;
using KanbanForOne.Models;

namespace KanbanForOne.Controls;

/// <summary>A light paper face with a curled corner, translucent torn tape and a lifted lower edge.</summary>
public sealed class StickerPaper : FrameworkElement
{
    internal static readonly DependencyProperty LiftProperty = DependencyProperty.Register(
        "Lift", typeof(double), typeof(StickerPaper), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly DependencyProperty PaperProperty = BrushProperty("Paper");
    private static readonly DependencyProperty TapeProperty = BrushProperty("Tape");
    private static readonly DependencyProperty EdgeProperty = BrushProperty("Edge");
    private static readonly DependencyProperty OutlineBrushProperty = BrushProperty("OutlineBrush");
    public static readonly DependencyProperty PaperColorProperty = DependencyProperty.Register(
        nameof(PaperColor), typeof(NoteColor), typeof(StickerPaper),
        new PropertyMetadata(NoteColor.Butter, (d, _) => ((StickerPaper)d).ApplyColor()));
    public NoteColor PaperColor { get => (NoteColor)GetValue(PaperColorProperty); set => SetValue(PaperColorProperty, value); }
    public static readonly DependencyProperty OutlinedProperty = DependencyProperty.Register(
        nameof(Outlined), typeof(bool), typeof(StickerPaper), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public bool Outlined { get => (bool)GetValue(OutlinedProperty); set => SetValue(OutlinedProperty, value); }
    private static readonly Geometry TapeShape = Geometry.Parse(
        "M 0,0 L 87,0 85,3 88,5 86,8 88,11 85,14 88,17 86,20 0,20 2,17 0,14 2,11 0,9 2,6 0,3 2,2 Z");
    private static readonly LinearGradientBrush PaperLight = Wash(0x20FFFFFF, 0x00FFFFFF, 0x0E7B521D);
    private static readonly LinearGradientBrush FoldLight = Wash(0x391E1C19, 0x32FFFFFF, 0x6CFFFFFF);
    private static readonly LinearGradientBrush TapeLight = Wash(0x51FFFFFF, 0x15FFFFFF, 0x27FFFFFF);
    private static readonly SolidColorBrush EdgeShadow = FrozenBrush(0x390F1720);
    private static readonly SolidColorBrush FoldShadow = FrozenBrush(0x220D1421);
    private static readonly SolidColorBrush TapeThread = FrozenBrush(0x32FFFFFF);
    private static readonly Pen Threads = new(TapeThread, 0.7);
    private static readonly string[] TapeColors = ["TaskDoingAccentBrush", "TaskDoneAccentBrush", "BlockedCardAccentBrush", "NoteCardHoverBorderBrush"];
    public static readonly DependencyProperty RaisedProperty = DependencyProperty.Register(
        nameof(Raised), typeof(bool), typeof(StickerPaper), new PropertyMetadata(false, (d, _) => ((StickerPaper)d).RefreshLift()));
    public static readonly DependencyProperty TagTextProperty = DependencyProperty.Register(
        nameof(TagText), typeof(string), typeof(StickerPaper), new PropertyMetadata(string.Empty, (d, e) => ((StickerPaper)d).SetTape(e.NewValue as string)));

    public bool Raised { get => (bool)GetValue(RaisedProperty); set => SetValue(RaisedProperty, value); }
    public string TagText { get => (string)GetValue(TagTextProperty); set => SetValue(TagTextProperty, value); }

    // Identical first tags always use the same tape, even after sorting or restarting.
    private void SetTape(string? tags)
    {
        var first = tags?.Split(',', 2)[0].Trim();
        var hash = 0u;
        foreach (var c in first ?? string.Empty) hash = unchecked(hash * 31 + c);
        SetResourceReference(TapeProperty, string.IsNullOrEmpty(first) ? "NoteCardHoverBorderBrush" : TapeColors[hash % TapeColors.Length]);
    }

    private double _tapeAngle;
    private double _tapeOffset;

    private void ApplyColor()
    {
        SetResourceReference(PaperProperty, NoteColorBrushConverter.Key(PaperColor, null));
        SetResourceReference(EdgeProperty, NoteColorBrushConverter.Key(PaperColor, "Edge"));
        SetResourceReference(OutlineBrushProperty, NoteColorBrushConverter.Key(PaperColor, "Ink"));
    }

    public StickerPaper()
    {
        ApplyColor();
        SetResourceReference(TapeProperty, "NoteCardHoverBorderBrush");
        DataContextChanged += (_, args) =>
        {
            var seed = args.NewValue is NoteItem note ? (uint)note.Id.GetHashCode() : 23u;
            _tapeAngle = (int)(seed % 13) - 6;
            _tapeOffset = (int)(seed / 13 % 33) - 16;
            InvalidateVisual();
        };
    }

    private void RefreshLift()
    {
        var target = Raised ? 1d : 0d;
        var from = (double)GetValue(LiftProperty);
        SetValue(LiftProperty, target);
        BeginAnimation(LiftProperty, !SystemParameters.ClientAreaAnimation ? null : new DoubleAnimation(from, target,
            TimeSpan.FromMilliseconds(210)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }

    private static DependencyProperty BrushProperty(string name) => DependencyProperty.Register(
        name, typeof(Brush), typeof(StickerPaper), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static Color ColorOf(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    private static SolidColorBrush FrozenBrush(uint argb)
    {
        var brush = new SolidColorBrush(ColorOf(argb));
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush Wash(uint first, uint middle, uint last)
    {
        var brush = new LinearGradientBrush(ColorOf(first), ColorOf(last), 76);
        brush.GradientStops.Add(new GradientStop(ColorOf(middle), .52));
        brush.Freeze();
        return brush;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 90 || h < 70) return;
        var lift = (double)GetValue(LiftProperty);
        var paper = (Brush)GetValue(PaperProperty);
        var edge = (Brush)GetValue(EdgeProperty);
        var fold = 20 + 15 * lift;
        var corner = new Point(w - fold, h);
        var side = new Point(w, h - fold);
        var sheet = new StreamGeometry();
        using (var g = sheet.Open())
        {
            g.BeginFigure(new Point(0, 0), true, true);
            g.LineTo(new Point(w, 0), true, true);
            g.LineTo(side, true, true);
            g.QuadraticBezierTo(new Point(w - fold * .27, h - fold * .22), corner, true, true);
            g.QuadraticBezierTo(new Point(w * .4, h + 3), new Point(0, h - 2), true, true);
        }

        // The bottom corners sit slightly farther from the wall than the taped top edge.
        for (var i = 9; i >= 1; i--)
        {
            var depth = i * (.48 + lift * .6);
            dc.PushOpacity(.13 - .01 * i);
            dc.PushTransform(new TranslateTransform(depth * .24, depth));
            dc.DrawGeometry(EdgeShadow, null, sheet);
            dc.Pop();
            dc.Pop();
        }
        dc.DrawGeometry(paper, new Pen(edge, 0.8), sheet);
        dc.DrawGeometry(PaperLight, null, sheet);

        var turn = new StreamGeometry();
        using (var g = turn.Open())
        {
            g.BeginFigure(side, true, true);
            g.QuadraticBezierTo(new Point(w - fold * .5, h - fold * 1.06), new Point(w - fold * .92, h - fold * .91), true, true);
            g.QuadraticBezierTo(new Point(w - fold * .87, h - fold * .5), corner, true, true);
            g.QuadraticBezierTo(new Point(w - fold * .27, h - fold * .22), side, true, true);
        }
        dc.PushTransform(new TranslateTransform(-1.4 - lift, -1));
        dc.DrawGeometry(FoldShadow, null, turn);
        dc.Pop();
        dc.DrawGeometry(paper, null, turn);
        dc.DrawGeometry(FoldLight, new Pen(edge, .6), turn);
        if (Outlined)
            dc.DrawGeometry(null, new Pen((Brush)GetValue(OutlineBrushProperty), 1.5), sheet);

        dc.PushTransform(new TranslateTransform(w / 2 - 44 + _tapeOffset, -9));
        dc.PushTransform(new RotateTransform(_tapeAngle, 44, 10));
        dc.PushOpacity(.29);
        dc.DrawGeometry((Brush)GetValue(TapeProperty), null, TapeShape);
        dc.Pop();
        dc.DrawGeometry(TapeLight, null, TapeShape);
        for (int x = 4; x < 84; x += 3)
            dc.DrawLine(Threads, new Point(x, 1), new Point(x + 1, 19));
        dc.Pop();
        dc.Pop();
    }
}
