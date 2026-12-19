using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using KanbanForOne.Models;
using KanbanForOne.ViewModels;

namespace KanbanForOne.Controls;

public partial class NotesView : UserControl
{
    private readonly DispatcherTimer _edgeScroll = new() { Interval = TimeSpan.FromMilliseconds(24) };
    private readonly HashSet<UIElement> _shiftedTiles = [];
    private Point _grip;
    private UniformGrid? _dragPanel;
    private int _dragIndex = -1;
    private int _dropIndex = -1;

    private void InitializeReordering()
    {
        WallScroll.AllowDrop = true;
        Tiles.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(Tiles, source) is UIElement tile)
                _grip = e.GetPosition(tile);
        };
        WallScroll.PreviewDragEnter += OnNoteDrag;
        WallScroll.PreviewDragOver += OnNoteDrag;
        WallScroll.PreviewDrop += OnNoteDrag;
        WallScroll.PreviewDragLeave += (sender, e) =>
        {
            if (_dragPanel is null) return;
            // WPF also raises DragLeave between neighbouring cards.
            e.Handled = true;
            if (!TryGetWallPointer(out _)) ResetReorder();
        };
        _edgeScroll.Tick += ScrollAtEdge;
        Unloaded += (_, _) => ResetReorder();
        IsVisibleChanged += (_, _) => { if (!IsVisible) ResetReorder(); };
    }

    private void OnNoteDrag(object sender, DragEventArgs e)
    {
        // Let normal file drops reach the note's attachment handler.
        if (!e.Data.GetDataPresent(DragDropFormats.NoteCard) ||
            e.Data.GetData(DragDropFormats.NoteCard) is not NoteItem note) return;

        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (DataContext is not BoardViewModel vm || note.IsArchived || !string.IsNullOrWhiteSpace(vm.NoteSearchText)
            || !vm.MoveCardCommand.CanExecute(null) || !e.AllowedEffects.HasFlag(DragDropEffects.Move)
            || Tiles.ItemContainerGenerator.ContainerFromIndex(0) is not UIElement first
            || VisualTreeHelper.GetParent(first) is not UniformGrid { Columns: > 0, ActualHeight: > 0, ActualWidth: > 0 } grid
            || grid.Children.Count != vm.Notes.Count)
        {
            ResetReorder();
            return;
        }

        if (_dragPanel != grid || _dragIndex < 0 || _dragIndex >= vm.Notes.Count || vm.Notes[_dragIndex] != note)
        {
            ResetReorder();
            _dragIndex = vm.Notes.IndexOf(note);
            if (_dragIndex < 0) return;
            _dragPanel = grid;
            _dropIndex = _dragIndex;
            grid.Children[_dragIndex].Opacity = 0.22;
            _shiftedTiles.Add(grid.Children[_dragIndex]);
            CardDragDropSession.Ended += OnDragSessionEnded;
        }

        e.Effects = DragDropEffects.Move;
        var pointer = e.GetPosition(grid);
        PreviewReorder(grid, pointer);
        if (e.RoutedEvent != DragDrop.PreviewDropEvent)
        {
            if (Math.Abs(EdgeSpeed(e.GetPosition(WallScroll).Y)) > 0) _edgeScroll.Start();
            else _edgeScroll.Stop();
            return;
        }

        var source = _dragIndex;
        var destination = _dropIndex;
        var offset = pointer - _grip - StickerSlots.From(grid).Offset(0, destination);
        ResetReorder();
        if (destination != source)
        {
            // MoveNoteAsync accepts a gap in the original sequence, before removal.
            var gap = StickerSlots.InsertionGap(source, destination);
            vm.MoveCardCommand.Execute(new CardDropPayload(note, KanbanColumnKind.Notes, gap));
        }

        if (SystemParameters.ClientAreaAnimation)
            Dispatcher.BeginInvoke(() => SettleNote(note, offset), DispatcherPriority.Loaded);
    }

    private void PreviewReorder(UniformGrid grid, Point pointer)
    {
        var layout = StickerSlots.From(grid);
        var target = layout.HitTest(pointer, _dropIndex);
        if (target == _dropIndex) return;

        // Move only containers that crossed the gap. Keep layout and data stable until release.
        for (var i = Math.Min(target, _dropIndex); i <= Math.Max(target, _dropIndex); ++i)
        {
            if (i == _dragIndex) continue;
            var tile = grid.Children[i];
            var destination = StickerSlots.PreviewIndex(i, _dragIndex, target);
            var to = layout.Offset(i, destination);
            var current = tile.RenderTransform.Value;
            var from = new Vector(current.OffsetX, current.OffsetY);
            var slide = new TranslateTransform(to.X, to.Y);
            tile.RenderTransform = slide;
            _shiftedTiles.Add(tile);
            if (!SystemParameters.ClientAreaAnimation) continue;

            // A wrapped card should not fly diagonally across an entire row.
            if (Math.Abs(from.X - to.X) > layout.Width * 1.4)
                from = to + new Vector(0, Math.Sign(from.Y - to.Y) * 22);
            AnimateOffset(slide, from, to, 165, new CubicEase { EasingMode = EasingMode.EaseOut });
        }

        var gap = layout.Offset(_dragIndex, target);
        grid.Children[_dragIndex].RenderTransform = new TranslateTransform(gap.X, gap.Y);
        _dropIndex = target;
    }

    private void SettleNote(NoteItem note, Vector offset)
    {
        if (!IsVisible || _dragPanel is not null ||
            Tiles.ItemContainerGenerator.ContainerFromItem(note) is not FrameworkElement tile) return;
        var shift = new TranslateTransform();
        var scale = new ScaleTransform(1, 1, tile.ActualWidth / 2, tile.ActualHeight / 2);
        var transform = new TransformGroup { Children = { scale, shift } };
        tile.RenderTransform = transform;
        var ease = new BackEase { Amplitude = 0.28, EasingMode = EasingMode.EaseOut };
        AnimateOffset(shift, offset, default, 225, ease);
        var settle = new DoubleAnimation(1.035, 1, TimeSpan.FromMilliseconds(225))
        {
            EasingFunction = ease, FillBehavior = FillBehavior.Stop
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, settle.Clone());
        settle.Completed += (_, _) =>
        {
            if (tile.RenderTransform == transform) tile.ClearValue(RenderTransformProperty);
        };
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, settle);
    }

    private static void AnimateOffset(TranslateTransform transform, Vector from, Vector to, int ms, IEasingFunction ease)
    {
        DoubleAnimation Axis(double start, double end) => new(start, end, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = ease, FillBehavior = FillBehavior.Stop
        };
        transform.BeginAnimation(TranslateTransform.XProperty, Axis(from.X, to.X));
        transform.BeginAnimation(TranslateTransform.YProperty, Axis(from.Y, to.Y));
    }

    private double EdgeSpeed(double y) =>
        15 * (Math.Clamp((y - WallScroll.ActualHeight + 56) / 56, 0, 1) - Math.Clamp((56 - y) / 56, 0, 1));

    private bool TryGetWallPointer(out Point point)
    {
        point = default;
        if (!IsVisible || !WallScroll.IsLoaded || !DragGhostAdorner.TryGetCursorScreenPosition(out var screen)) return false;
        point = WallScroll.PointFromScreen(screen);
        return new Rect(WallScroll.RenderSize).Contains(point);
    }

    private void ScrollAtEdge(object? sender, EventArgs e)
    {
        if (_dragPanel is not { } panel || _dragIndex >= panel.Children.Count || _dropIndex >= panel.Children.Count
            || !TryGetWallPointer(out var pointer))
        {
            ResetReorder();
            return;
        }
        PreviewReorder(panel, WallScroll.TranslatePoint(pointer, panel));
        var next = Math.Clamp(WallScroll.VerticalOffset + EdgeSpeed(pointer.Y), 0, WallScroll.ScrollableHeight);
        if (Math.Abs(next - WallScroll.VerticalOffset) < 0.1) _edgeScroll.Stop();
        else WallScroll.ScrollToVerticalOffset(next);
    }

    private void OnDragSessionEnded(object? sender, EventArgs e) => ResetReorder();

    private void ResetReorder()
    {
        _edgeScroll.Stop();
        CardDragDropSession.Ended -= OnDragSessionEnded;
        foreach (var tile in _shiftedTiles)
        {
            tile.ClearValue(RenderTransformProperty);
            tile.ClearValue(OpacityProperty);
        }
        _shiftedTiles.Clear();
        _dragPanel = null;
        _dragIndex = _dropIndex = -1;
    }
}

internal readonly record struct StickerSlots(int Count, int Columns, double Width, double Height)
{
    public static StickerSlots From(UniformGrid grid)
    {
        var count = grid.Children.Count;
        var rows = (count + grid.Columns - 1) / grid.Columns;
        return new(count, grid.Columns, grid.ActualWidth / grid.Columns, grid.ActualHeight / rows);
    }

    public int HitTest(Point pointer, int previous)
    {
        // Keep a small dead band at seams to prevent jitter when crossing a cell.
        var last = Offset(0, previous);
        var bounds = new Rect(last.X, last.Y, Width, Height);
        bounds.Inflate(7, 7);
        if (bounds.Contains(pointer)) return previous;
        int column = Math.Clamp((int)(pointer.X / Width), 0, Columns - 1);
        int row = Math.Max((int)(pointer.Y / Height), 0);
        return Math.Min(row * Columns + column, Count - 1);
    }

    public Vector Offset(int from, int to) =>
        new((to % Columns - from % Columns) * Width, (to / Columns - from / Columns) * Height);

    public static int InsertionGap(int source, int destination) => destination > source ? destination + 1 : destination;

    public static int PreviewIndex(int index, int source, int destination)
    {
        if (index == source) return destination;
        if (index > source && index <= destination) return index - 1;
        if (index < source && index >= destination) return index + 1;
        return index;
    }
}
