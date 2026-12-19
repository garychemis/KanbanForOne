using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using KanbanForOne.Models;

namespace KanbanForOne.Controls;

public partial class KanbanColumnControl : UserControl
{
    // 对齐 TaskCardControl 常规外边距。上下留白不同，卡体中线与容器中线相差 2 DIP。
    private const double CardTopInset = 4;
    private const double CardBottomInset = 8;
    private const double HalfCardSpacing = (CardTopInset + CardBottomInset) / 2;
    private const double CardCenterOffset = (CardTopInset - CardBottomInset) / 2;
    private readonly List<DropBounds> _visibleCards = [];
    private readonly Dictionary<ListBoxItem, TranslateTransform> _shifts = [];
    private int _lastDropIndex = -1;
    private double _lastReferenceY;

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title),
        typeof(string),
        typeof(KanbanColumnControl),
        new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty SubtitleProperty = DependencyProperty.Register(
        nameof(Subtitle),
        typeof(string),
        typeof(KanbanColumnControl),
        new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource),
        typeof(IEnumerable),
        typeof(KanbanColumnControl),
        new PropertyMetadata(null));

    public static readonly DependencyProperty ItemTemplateProperty = DependencyProperty.Register(
        nameof(ItemTemplate),
        typeof(DataTemplate),
        typeof(KanbanColumnControl),
        new PropertyMetadata(null));

    public static readonly DependencyProperty ColumnKindProperty = DependencyProperty.Register(
        nameof(ColumnKind),
        typeof(KanbanColumnKind),
        typeof(KanbanColumnControl),
        new PropertyMetadata(KanbanColumnKind.Todo));

    public static readonly DependencyProperty IsArchiveFilterProperty = DependencyProperty.Register(
        nameof(IsArchiveFilter),
        typeof(bool),
        typeof(KanbanColumnControl),
        new PropertyMetadata(false));

    public static readonly DependencyProperty AddCommandProperty = DependencyProperty.Register(
        nameof(AddCommand),
        typeof(ICommand),
        typeof(KanbanColumnControl),
        new PropertyMetadata(null));

    public static readonly DependencyProperty AddCommandParameterProperty = DependencyProperty.Register(
        nameof(AddCommandParameter),
        typeof(object),
        typeof(KanbanColumnControl),
        new PropertyMetadata(null));

    public static readonly DependencyProperty DropCommandProperty = DependencyProperty.Register(
        nameof(DropCommand),
        typeof(ICommand),
        typeof(KanbanColumnControl),
        new PropertyMetadata(null));

    public KanbanColumnControl()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        CardItems.ItemContainerGenerator.ItemsChanged += (_, _) => ResetDragState();
        CardItems.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnScrollChanged));
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Subtitle
    {
        get => (string)GetValue(SubtitleProperty);
        set => SetValue(SubtitleProperty, value);
    }

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public DataTemplate? ItemTemplate
    {
        get => (DataTemplate?)GetValue(ItemTemplateProperty);
        set => SetValue(ItemTemplateProperty, value);
    }

    public KanbanColumnKind ColumnKind
    {
        get => (KanbanColumnKind)GetValue(ColumnKindProperty);
        set => SetValue(ColumnKindProperty, value);
    }

    public bool IsArchiveFilter
    {
        get => (bool)GetValue(IsArchiveFilterProperty);
        set => SetValue(IsArchiveFilterProperty, value);
    }

    public ICommand? AddCommand
    {
        get => (ICommand?)GetValue(AddCommandProperty);
        set => SetValue(AddCommandProperty, value);
    }

    public object? AddCommandParameter
    {
        get => GetValue(AddCommandParameterProperty);
        set => SetValue(AddCommandParameterProperty, value);
    }

    public ICommand? DropCommand
    {
        get => (ICommand?)GetValue(DropCommandProperty);
        set => SetValue(DropCommandProperty, value);
    }

    private void OnDragEnter(object sender, DragEventArgs e)
    {
        UpdateDragState(e);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        UpdateDragState(e);
    }

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        if (!IsPointerInsideColumn(e))
        {
            ResetDragState(easeBack: true);
        }
    }

    private void OnPreviewDrop(object sender, DragEventArgs e)
    {
        if (GetDraggedCard(e) is not null)
        {
            HandleCardDrop(e);
        }
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        HandleCardDrop(e);
    }

    private void HandleCardDrop(DragEventArgs e)
    {
        var card = GetDraggedCard(e);

        if (card is null || !AcceptsCard(card))
        {
            ResetDragState();
            return;
        }

        var (targetIndex, _) = GetDropGap(GetSortReferenceY(e, DropArea));
        ResetDragState();
        e.Handled = true;

        // 目标是移除源卡前的间隙。相邻的两个间隙都表示原位放下。
        if (targetIndex < 0 || IsOriginalGap(card, targetIndex))
        {
            return;
        }

        CommitDrop(new CardDropPayload(card, ColumnKind, targetIndex));
    }

    internal void CommitDrop(CardDropPayload payload)
    {
        if (DropCommand?.CanExecute(payload) != true)
        {
            return;
        }

        if (payload.Item is not TaskItem task || !SystemParameters.ClientAreaAnimation)
        {
            DropCommand.Execute(payload);
            return;
        }

        // Only the source and destination can reflow. Keep visible rows for one layout pass.
        var generator = CardItems.ItemContainerGenerator;
        var before = generator.ContainerFromItem(task) is ListBoxItem container
            ? generator.IndexFromContainer(container) : -1;
        var neighbors = new List<(ListBoxItem Row, TaskItem Item, double Top)>();
        SnapshotRows(task, neighbors);
        if (before < 0 && Parent is Panel board)
        {
            var source = board.Children.OfType<KanbanColumnControl>()
                .FirstOrDefault(lane => lane != this && lane.ColumnKind != KanbanColumnKind.Notes &&
                    lane.CardItems.ItemContainerGenerator.ContainerFromItem(task) is not null);
            source?.SnapshotRows(task, neighbors);
        }
        DropCommand.Execute(payload);

        Dispatcher.InvokeAsync(() =>
        {
            if (!IsVisible || IsArchiveFilter) return;
            foreach (var (row, item, top) in neighbors)
            {
                if (!row.IsVisible || !ReferenceEquals(row.Content, item)) continue;
                var delta = top - VisualTreeHelper.GetOffset(row).Y;
                if (Math.Abs(delta) >= 1)
                    FindDescendant<TaskCardControl>(row)?.SlideFrom(delta);
            }
            PlayLanding(task, before);
        }, DispatcherPriority.Input);
    }

    private void SnapshotRows(TaskItem moving, List<(ListBoxItem, TaskItem, double)> rows)
    {
        foreach (var (row, _) in VisibleRows())
        {
            if (row.Content is TaskItem item && item != moving)
                rows.Add((row, item, VisualTreeHelper.GetOffset(row).Y));
        }
    }

    // Use layout positions so that the temporary render offsets never affect hit testing.
    private IEnumerable<(ListBoxItem Row, double Top)> VisibleRows()
    {
        if (FindDescendant<VirtualizingStackPanel>(CardItems) is not { } panel) yield break;
        var origin = panel.TranslatePoint(new Point(), DropArea).Y;
        var count = VisualTreeHelper.GetChildrenCount(panel);
        for (int i = 0; i < count; i++)
        {
            if (VisualTreeHelper.GetChild(panel, i) is not ListBoxItem row || row.ActualHeight <= 0) continue;
            var top = origin + VisualTreeHelper.GetOffset(row).Y;
            if (top < DropArea.ActualHeight && top + row.ActualHeight > 0)
                yield return (row, top);
        }
    }

    private bool IsOriginalGap(object card, int index) =>
        (index > 0 && ReferenceEquals(CardItems.Items[index - 1], card)) ||
        (index < CardItems.Items.Count && ReferenceEquals(CardItems.Items[index], card));

    private void PlayLanding(TaskItem task, int previousIndex)
    {
        var generator = CardItems.ItemContainerGenerator;
        if (IsVisible && !IsArchiveFilter &&
            generator.ContainerFromItem(task) is ListBoxItem container &&
            generator.IndexFromContainer(container) != previousIndex &&
            FindDescendant<TaskCardControl>(container) is { IsCompact: false } card &&
            ReferenceEquals(card.DataContext, task))
        {
            card.PlayLanding();
        }
    }

    private void OnAddButtonClick(object sender, RoutedEventArgs e)
    {
        var payload = new CardCreatePayload(ColumnKind, GetCreateAnchorBounds(), GetHostSize());

        if (AddCommand?.CanExecute(payload) == true)
        {
            AddCommand.Execute(payload);
        }

        e.Handled = true;
    }

    private Rect GetCreateAnchorBounds()
    {
        var host = Window.GetWindow(this)?.Content as Visual;

        if (host is null)
        {
            return new Rect(0, 0, ActualWidth, ActualHeight);
        }

        var origin = CardItems.TransformToAncestor(host).Transform(new Point(0, 0));
        var top = origin.Y;

        if (CardItems.Items.Count > 0 &&
            CardItems.ItemContainerGenerator.ContainerFromIndex(CardItems.Items.Count - 1) is FrameworkElement lastContainer)
        {
            var lastOrigin = lastContainer.TransformToAncestor(host).Transform(new Point(0, 0));
            top = lastOrigin.Y + lastContainer.ActualHeight;
        }

        return new Rect(
            origin.X,
            top,
            Math.Max(CardItems.ActualWidth, ActualWidth - 8),
            ColumnKind == KanbanColumnKind.Notes ? 88 : 92);
    }

    private Size GetHostSize()
    {
        return Window.GetWindow(this)?.Content is FrameworkElement host
            ? new Size(host.ActualWidth, host.ActualHeight)
            : Size.Empty;
    }

    private bool AcceptsCard(object? card) => !IsArchiveFilter && (ColumnKind == KanbanColumnKind.Notes
        ? card is NoteItem { IsArchived: false }
        : card is TaskItem { IsArchived: false });

    private void UpdateDragState(DragEventArgs e)
    {
        var isAllowed = AcceptsCard(GetDraggedCard(e));
        e.Effects = isAllowed ? DragDropEffects.Move : DragDropEffects.None;

        if (isAllowed)
        {
            ShowDropIndicator(GetSortReferenceY(e, DropArea));
        }
        else
        {
            ResetDragState();
        }

        e.Handled = true;
    }

    private object? GetDraggedCard(DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DragDropFormats.TaskCard))
        {
            return e.Data.GetData(DragDropFormats.TaskCard);
        }

        if (e.Data.GetDataPresent(DragDropFormats.NoteCard))
        {
            return e.Data.GetData(DragDropFormats.NoteCard);
        }

        return null;
    }

    private void ResetDragState(bool easeBack = false)
    {
        if (_lastDropIndex >= 0)
        {
            DropIndicator.Visibility = Visibility.Hidden;
            IndicatorOffset.BeginAnimation(TranslateTransform.YProperty, null);
            _lastDropIndex = -1;
        }

        if (easeBack && SystemParameters.ClientAreaAnimation)
        {
            // 离开列时柔和复位；拖动结束或容器被回收时再清除变换。
            foreach (var transform in _shifts.Values)
            {
                Slide(transform, 0);
            }
            _visibleCards.Clear();
        }
        else
        {
            InvalidateDropBounds();
        }
    }

    internal void ShowDropIndicator(double referenceY)
    {
        if (IsArchiveFilter)
        {
            ResetDragState();
            return;
        }

        _lastReferenceY = referenceY;
        var geometryChanged = CardItems.HasItems && _visibleCards.Count == 0;
        var (index, center) = GetDropGap(referenceY);
        if (index < 0)
        {
            ResetDragState();
            return;
        }

        if (index == _lastDropIndex && !geometryChanged)
        {
            return;
        }

        var makeRoom = _visibleCards.Count > 0 && SystemParameters.ClientAreaAnimation &&
            ColumnKind != KanbanColumnKind.Notes;
        if (!makeRoom && _visibleCards.Count > 0 && index == _visibleCards[0].Index)
        {
            center = _visibleCards[0].Top + CardTopInset;
        }

        var radius = DropIndicator.Height / 2;
        var top = Math.Clamp(center - radius, 0, Math.Max(0, DropArea.ActualHeight - DropIndicator.Height));
        Slide(IndicatorOffset, top, _lastDropIndex >= 0 && !geometryChanged);
        DropIndicator.Visibility = Visibility.Visible;
        _lastDropIndex = index;

        if (makeRoom)
        {
            MakeRoom(index);
        }
    }

    private void MakeRoom(int index)
    {
        var generator = CardItems.ItemContainerGenerator;
        // 第一张卡的上方没有留白，避免把它移出视口。
        var first = _visibleCards[0].Index;
        var above = index - 1 > first ? generator.ContainerFromIndex(index - 1) as ListBoxItem : null;
        var below = index <= _visibleCards[^1].Index ? generator.ContainerFromIndex(index) as ListBoxItem : null;
        foreach (var (item, transform) in _shifts)
        {
            if (item != above && item != below)
            {
                Slide(transform, 0);
            }
        }

        if (above is not null)
        {
            Shift(above, -3);
        }
        if (below is not null)
        {
            Shift(below, index == first ? CardBottomInset : 3);
        }
    }

    private void Shift(ListBoxItem item, double y)
    {
        if (!_shifts.TryGetValue(item, out var transform))
        {
            transform = new TranslateTransform();
            item.RenderTransform = transform;
            _shifts.Add(item, transform);
        }

        Slide(transform, y);
    }

    private static void Slide(TranslateTransform transform, double to, bool animate = true)
    {
        if (!animate || !SystemParameters.ClientAreaAnimation)
        {
            if (transform.HasAnimatedProperties)
            {
                transform.BeginAnimation(TranslateTransform.YProperty, null);
            }
            transform.Y = to;
            return;
        }

        if ((double)transform.GetAnimationBaseValue(TranslateTransform.YProperty) == to)
        {
            return;
        }

        var from = transform.Y;
        transform.Y = to;
        transform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(105))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        });
    }

    private bool IsPointerInsideColumn(DragEventArgs e)
    {
        var position = e.GetPosition(ColumnBorder);
        return position.X >= 0
            && position.Y >= 0
            && position.X <= ColumnBorder.ActualWidth
            && position.Y <= ColumnBorder.ActualHeight;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        CardDragDropSession.Ended -= OnCardDragEnded;
        CardDragDropSession.Ended += OnCardDragEnded;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        CardDragDropSession.Ended -= OnCardDragEnded;
        ResetDragState();
    }

    private void OnCardDragEnded(object? sender, EventArgs e)
    {
        ResetDragState();
    }

    private double GetSortReferenceY(DragEventArgs e, UIElement relativeTo)
    {
        var pointerY = e.GetPosition(relativeTo).Y;

        if (GetDragMetrics(e) is not { CardHeight: > 0 } metrics)
        {
            return pointerY;
        }

        return pointerY + metrics.CardHeight / 2 - metrics.CursorOffsetY;
    }

    private CardDragMetrics? GetDragMetrics(DragEventArgs e)
    {
        return e.Data.GetDataPresent(DragDropFormats.CardDragMetrics)
            ? e.Data.GetData(DragDropFormats.CardDragMetrics) as CardDragMetrics
            : null;
    }

    private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_lastDropIndex >= 0)
        {
            // 像素滚动只更新几何，仍在视口内的同一张卡不重启动画。
            _visibleCards.Clear();
            ShowDropIndicator(_lastReferenceY);
        }
    }

    private void OnContainerRecycled(object sender, CleanUpVirtualizedItemEventArgs e)
    {
        if (e.UIElement is ListBoxItem item && _shifts.Remove(item))
        {
            item.ClearValue(RenderTransformProperty);
        }
        _visibleCards.Clear();
    }

    private void InvalidateDropBounds()
    {
        foreach (var item in _shifts.Keys)
        {
            item.ClearValue(RenderTransformProperty);
        }
        _shifts.Clear();
        _visibleCards.Clear();
    }

    private (int Index, double Center) GetDropGap(double referenceY)
    {
        if (CardItems.Items.Count == 0)
        {
            return (0, HalfCardSpacing);
        }

        if (_visibleCards.Count == 0)
        {
            foreach (var (row, top) in VisibleRows())
            {
                var index = CardItems.ItemContainerGenerator.IndexFromContainer(row);
                if (index >= 0)
                    _visibleCards.Add(new DropBounds(index, top, top + row.ActualHeight));
            }
            _visibleCards.Sort(static (a, b) => a.Index.CompareTo(b.Index));
        }

        return FindDropGap(_visibleCards, referenceY, _lastDropIndex);
    }

    internal readonly record struct DropBounds(int Index, double Top, double Bottom);

    internal static (int Index, double Center) FindDropGap(IReadOnlyList<DropBounds> cards, double y, int previous)
    {
        if (cards.Count == 0)
        {
            return (-1, 0);
        }

        // 穿过卡片中线后保留 4 DIP 缓冲，鼠标静止或微小回移时不会来回换位。
        var lo = 0;
        var hi = cards.Count;
        while (lo < hi)
        {
            var mid = lo + (hi - lo) / 2;
            var card = cards[mid];
            var threshold = (card.Top + card.Bottom) / 2 + CardCenterOffset;
            if (previous >= 0)
            {
                threshold += previous <= card.Index ? 4 : -4;
            }

            if (y < threshold)
            {
                hi = mid;
            }
            else
            {
                lo = mid + 1;
            }
        }

        // 末张可见卡之后仍可能有未实现的项，不能直接返回整列长度。
        return lo == cards.Count
            ? (cards[^1].Index + 1, cards[^1].Bottom + CardCenterOffset)
            : (cards[lo].Index, cards[lo].Top + (lo == 0 ? HalfCardSpacing : CardCenterOffset));
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : Visual
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                return match;
            }

            if (FindDescendant<T>(child) is { } nested)
            {
                return nested;
            }
        }
        return null;
    }
}
