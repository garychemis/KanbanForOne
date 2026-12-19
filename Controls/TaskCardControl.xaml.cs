using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using KanbanForOne.Models;

namespace KanbanForOne.Controls;

public partial class TaskCardControl : UserControl
{
    public static readonly DependencyProperty OpenCommandProperty = DependencyProperty.Register(
        nameof(OpenCommand),
        typeof(ICommand),
        typeof(TaskCardControl),
        new PropertyMetadata(null));

    public static readonly DependencyProperty AttachFilesCommandProperty = DependencyProperty.Register(
        nameof(AttachFilesCommand),
        typeof(ICommand),
        typeof(TaskCardControl),
        new PropertyMetadata(null));

    public static readonly DependencyProperty RestoreCommandProperty = DependencyProperty.Register(
        nameof(RestoreCommand),
        typeof(ICommand),
        typeof(TaskCardControl),
        new PropertyMetadata(null));

    public static readonly DependencyProperty IsCompactProperty = DependencyProperty.Register(
        nameof(IsCompact),
        typeof(bool),
        typeof(TaskCardControl),
        new PropertyMetadata(false));

    private Point _dragStartPoint;
    private bool _pressedHere;
    private bool _isDraggingCard;
    private AdornerLayer? _dragGhostLayer;
    private DragGhostAdorner? _dragGhostAdorner;

    public TaskCardControl()
    {
        InitializeComponent();
        MouseEnter += (_, _) => UpdateMotion();
        MouseLeave += (_, _) => UpdateMotion();
        IsKeyboardFocusWithinChanged += (_, _) => UpdateMotion();
        DataContextChanged += (_, _) => ResetInteraction();
        Unloaded += (_, _) => ResetInteraction();
    }

    public ICommand? OpenCommand
    {
        get => (ICommand?)GetValue(OpenCommandProperty);
        set => SetValue(OpenCommandProperty, value);
    }

    public ICommand? AttachFilesCommand
    {
        get => (ICommand?)GetValue(AttachFilesCommandProperty);
        set => SetValue(AttachFilesCommandProperty, value);
    }

    public ICommand? RestoreCommand
    {
        get => (ICommand?)GetValue(RestoreCommandProperty);
        set => SetValue(RestoreCommandProperty, value);
    }

    public bool IsCompact
    {
        get => (bool)GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    private void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (InlineRestoreButton.IsMouseOver || _isDraggingCard || DataContext is not TaskItem) return;

        _dragStartPoint = e.GetPosition(CardSlot);
        if (IsLoaded && !CaptureMouse()) return;
        _pressedHere = true;
        e.Handled = true;
        UpdateMotion();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (!_pressedHere) return;
        _pressedHere = false;
        UpdateMotion();
    }

    private void EndPress()
    {
        _pressedHere = false;
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (_isDraggingCard || !_pressedHere) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndPress();
            UpdateMotion();
            return;
        }

        var position = e.GetPosition(CardSlot);
        if (DataContext is not TaskItem task || task.IsArchived ||
            (Math.Abs(position.X - _dragStartPoint.X) <= SystemParameters.MinimumHorizontalDragDistance &&
             Math.Abs(position.Y - _dragStartPoint.Y) <= SystemParameters.MinimumVerticalDragDistance)) return;

        _isDraggingCard = true;
        try
        {
            EndPress();
            ResetMotion();
            // Keep the original grip point even if the first move event crossed a whole card.
            var grip = _dragStartPoint;
            var data = new DataObject();
            data.SetData(DragDropFormats.TaskCard, task);
            data.SetData(DragDropFormats.CardDragMetrics, new CardDragMetrics(grip.Y, CardBorder.ActualHeight));
            BeginDragGhost(grip);
            CardBorder.Opacity = 0.32;
            GiveFeedback += OnDragGiveFeedback;
            DragDrop.DoDragDrop(this, data, DragDropEffects.Move);
        }
        finally
        {
            GiveFeedback -= OnDragGiveFeedback;
            RemoveDragGhost();
            _isDraggingCard = false;
            CardBorder.Opacity = 1;
            CardDragDropSession.NotifyEnded();
            UpdateMotion();
        }
    }

    private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_pressedHere) return;
        EndPress();
        UpdateMotion();
        e.Handled = true;
        if (IsMouseOver && !_isDraggingCard) OpenTask();
    }

    private void OnCardKeyDown(object sender, KeyEventArgs e)
    {
        if (IsKeyboardFocused && e.Key is Key.Enter or Key.Space)
        {
            e.Handled = true;
            if (!e.IsRepeat) OpenTask();
        }
    }

    private void OpenTask()
    {
        if (DataContext is TaskItem task && OpenCommand?.CanExecute(task) == true)
        {
            OpenCommand.Execute(new CardOpenPayload(task, GetAnchorBounds(), GetHostSize()));
        }
    }

    private void OnInlineRestoreClick(object sender, RoutedEventArgs e)
    {
        if (_isDraggingCard || DataContext is not TaskItem task)
        {
            return;
        }

        e.Handled = true;
        if (RestoreCommand?.CanExecute(task) == true)
        {
            RestoreCommand.Execute(task);
        }
    }

    private Rect GetAnchorBounds()
    {
        var host = Window.GetWindow(this)?.Content as Visual;

        if (host is null)
        {
            return new Rect(0, 0, ActualWidth, ActualHeight);
        }

        return CardBorder.TransformToAncestor(host).TransformBounds(new Rect(CardBorder.RenderSize));
    }

    private Size GetHostSize()
    {
        return Window.GetWindow(this)?.Content is FrameworkElement host
            ? new Size(host.ActualWidth, host.ActualHeight)
            : Size.Empty;
    }

    private void OnFileDragEnter(object sender, DragEventArgs e)
    {
        UpdateFileDragState(e);
    }

    private void OnFileDragOver(object sender, DragEventArgs e)
    {
        UpdateFileDragState(e);
    }

    private void OnFileDragLeave(object sender, DragEventArgs e)
    {
        ClearFileHint();
    }

    private void OnFileDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            return;
        }

        if (DataContext is TaskItem task)
        {
            var files = ((string[])e.Data.GetData(DataFormats.FileDrop)).Where(File.Exists).ToArray();
            var payload = new FileDropPayload(task, files);

            if (AttachFilesCommand?.CanExecute(payload) == true)
            {
                AttachFilesCommand.Execute(payload);
            }
        }

        ClearFileHint();
        e.Handled = true;
    }

    private void UpdateFileDragState(DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            return;
        }

        e.Effects = DragDropEffects.Copy;
        if (DropHint.Visibility != Visibility.Visible)
        {
            DropHint.Visibility = Visibility.Visible;
            UpdateMotion();
        }
        e.Handled = true;
    }

    private void ClearFileHint()
    {
        if (DropHint.Visibility != Visibility.Visible) return;
        DropHint.Visibility = Visibility.Collapsed;
        UpdateMotion();
    }

    private void ResetInteraction()
    {
        if (_pressedHere) EndPress();
        DropHint.Visibility = Visibility.Collapsed;
        CardBorder.Opacity = 1;
        ResetMotion();
    }

    private void BeginDragGhost(Point cursorOffset)
    {
        RemoveDragGhost();

        var adornedElement = Window.GetWindow(this)?.Content as UIElement ?? this;
        var layer = AdornerLayer.GetAdornerLayer(adornedElement);

        if (layer is null)
        {
            adornedElement = this;
            layer = AdornerLayer.GetAdornerLayer(this);
        }

        if (layer is null || CardBorder.ActualWidth <= 0 || CardBorder.ActualHeight <= 0)
        {
            return;
        }

        _dragGhostLayer = layer;
        _dragGhostAdorner = new DragGhostAdorner(adornedElement, CardBorder, cursorOffset);
        _dragGhostLayer.Add(_dragGhostAdorner);
        UpdateDragGhostPosition();
    }

    private void OnDragGiveFeedback(object sender, GiveFeedbackEventArgs e)
    {
        UpdateDragGhostPosition();
        e.UseDefaultCursors = true;
        e.Handled = true;
    }

    private void UpdateDragGhostPosition()
    {
        if (_dragGhostAdorner is not null &&
            DragGhostAdorner.TryGetCursorScreenPosition(out var screenPosition))
        {
            _dragGhostAdorner.UpdatePositionFromScreen(screenPosition);
        }
    }

    private void RemoveDragGhost()
    {
        if (_dragGhostLayer is not null && _dragGhostAdorner is not null)
        {
            _dragGhostLayer.Remove(_dragGhostAdorner);
        }

        _dragGhostLayer = null;
        _dragGhostAdorner = null;
    }
}

// The card uses short dates. Its tooltip and automation name retain the full model range.
public sealed class CardDateLabelConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        var start = (values[0] as DateTime?)?.Date;
        var end = (values[1] as DateTime?)?.Date;
        if (start > end) (start, end) = (end, start);
        var today = DateTime.Today;
        var crossYear = start.HasValue && end.HasValue && start.Value.Year != end.Value.Year;
        string Stamp(DateTime day) => day.ToString(
            crossYear || day.Year != today.Year ? "yyyy/MM/dd" : "MM/dd", CultureInfo.InvariantCulture);

        if (end is null) return start is null ? string.Empty : $"{Stamp(start.Value)} 起";
        if (values[2] is true) return $"{Stamp(end.Value)} 超期";
        if (end == today) return "今天截止";
        if (start is null) return $"{Stamp(end.Value)} 截止";
        return start == end ? Stamp(end.Value) : $"{Stamp(start.Value)}–{Stamp(end.Value)}";
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class CardTagPreviewConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var tags = (value as string ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return tags.Length > 2 ? new[] { tags[0], tags[1], $"+{tags.Length - 2}" } : tags;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
