using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Animation;
using KanbanForOne.ViewModels;
using System.Windows.Threading;
using KanbanForOne.Models;

namespace KanbanForOne.Controls;

public partial class NoteCardControl : UserControl
{
    public static readonly DependencyProperty OpenCommandProperty = DependencyProperty.Register(
        nameof(OpenCommand),
        typeof(ICommand),
        typeof(NoteCardControl),
        new PropertyMetadata(null));

    public static readonly DependencyProperty AttachFilesCommandProperty = DependencyProperty.Register(
        nameof(AttachFilesCommand),
        typeof(ICommand),
        typeof(NoteCardControl),
        new PropertyMetadata(null));

    public static readonly DependencyProperty RestoreCommandProperty = DependencyProperty.Register(
        nameof(RestoreCommand),
        typeof(ICommand),
        typeof(NoteCardControl),
        new PropertyMetadata(null));

    public static readonly DependencyProperty IsCompactProperty = DependencyProperty.Register(
        nameof(IsCompact),
        typeof(bool),
        typeof(NoteCardControl),
        new PropertyMetadata(false));

    public static readonly DependencyProperty IsStickerProperty = DependencyProperty.Register(
        nameof(IsSticker), typeof(bool), typeof(NoteCardControl),
        new PropertyMetadata(false, (d, _) => ((NoteCardControl)d).UpdatePaper(false)));

    public bool IsSticker
    {
        get => (bool)GetValue(IsStickerProperty);
        set => SetValue(IsStickerProperty, value);
    }

    public static readonly DependencyProperty IsPaperRaisedProperty = DependencyProperty.Register(
        nameof(IsPaperRaised), typeof(bool), typeof(NoteCardControl), new PropertyMetadata(false));
    public bool IsPaperRaised => (bool)GetValue(IsPaperRaisedProperty);

    private bool _pressedHere;
    private bool _ignoreClick;
    private Point _dragStartPoint;
    private bool _isDraggingCard;
    private AdornerLayer? _dragGhostLayer;
    private DragGhostAdorner? _dragGhostAdorner;

    public NoteCardControl()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => UpdatePaper(false);
        MouseEnter += (_, _) => UpdatePaper(true);
        MouseLeave += (_, _) => UpdatePaper(true);
        IsKeyboardFocusWithinChanged += (_, _) => UpdatePaper(true);
    }

    private void UpdatePaper(bool animate)
    {
        if (PaperLift is null || !IsSticker) return;
        var raised = IsMouseOver || IsKeyboardFocusWithin;
        var seed = DataContext is NoteItem note ? (uint)note.Id.GetHashCode() : 0;
        var restingAngle = ((int)(seed / 17 % 15) - 7) * .26;
        SetValue(IsPaperRaisedProperty, raised);
        Move(PaperLift, TranslateTransform.YProperty, raised ? -5 : 0);
        Move(PaperAngle, RotateTransform.AngleProperty, raised ? 0 : restingAngle);
        Move(PaperScale, ScaleTransform.ScaleXProperty, raised ? 1.025 : 1);
        Move(PaperScale, ScaleTransform.ScaleYProperty, raised ? 1.025 : 1);

        void Move(Animatable element, DependencyProperty property, double to)
        {
            var from = (double)element.GetValue(property);
            element.SetValue(property, to);
            element.BeginAnimation(property, !animate || !SystemParameters.ClientAreaAnimation ? null :
                new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(raised ? 175 : 250))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                    FillBehavior = FillBehavior.Stop
                });
        }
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
        _ignoreClick = false;
        _pressedHere = true;
        _dragStartPoint = e.GetPosition(this);
        _isDraggingCard = false;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (_isDraggingCard)
        {
            return;
        }

        if (!_pressedHere || e.LeftButton != MouseButtonState.Pressed || DataContext is not NoteItem note)
        {
            return;
        }

        var position = e.GetPosition(this);
        var movedFarEnough = Math.Abs(position.X - _dragStartPoint.X) > SystemParameters.MinimumHorizontalDragDistance
            || Math.Abs(position.Y - _dragStartPoint.Y) > SystemParameters.MinimumVerticalDragDistance;

        if (!movedFarEnough)
        {
            return;
        }

        if (IsSticker && Window.GetWindow(this)?.DataContext is MainWindowViewModel vm &&
            !string.IsNullOrWhiteSpace(vm.Board.NoteSearchText))
        {
            _ignoreClick = true;
            return;
        }
        _pressedHere = false;
        _isDraggingCard = true;
        var data = new DataObject();
        var cursorOffset = e.GetPosition(CardBorder);
        data.SetData(DragDropFormats.NoteCard, note);
        data.SetData(DragDropFormats.CardDragMetrics, new CardDragMetrics(cursorOffset.Y, CardBorder.ActualHeight));

        BeginDragGhost(cursorOffset);
        ApplyDraggingVisualState();
        FlushDragVisualState();
        GiveFeedback += OnDragGiveFeedback;

        try
        {
            DragDrop.DoDragDrop(this, data, DragDropEffects.Move);
        }
        finally
        {
            GiveFeedback -= OnDragGiveFeedback;
            RemoveDragGhost();
            CardDragDropSession.NotifyEnded();
            ResetVisualState();
        }
    }

    private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _pressedHere = false;
        if (_isDraggingCard)
        {
            _isDraggingCard = false;
            return;
        }

        if (!_ignoreClick) OpenNote();
    }

    private void OnCardKeyDown(object sender, KeyEventArgs e)
    {
        if (IsKeyboardFocused && e.Key is Key.Enter or Key.Space)
        {
            e.Handled = true;
            if (!e.IsRepeat) OpenNote();
        }
    }

    private void OpenNote()
    {
        if (DataContext is NoteItem note && OpenCommand?.CanExecute(note) == true)
        {
            OpenCommand.Execute(new CardOpenPayload(note, GetAnchorBounds(), GetHostSize()));
        }
    }

    private void OnInlineRestoreClick(object sender, RoutedEventArgs e)
    {
        if (_isDraggingCard || DataContext is not NoteItem note)
        {
            return;
        }

        e.Handled = true;
        if (RestoreCommand?.CanExecute(note) == true)
        {
            RestoreCommand.Execute(note);
        }
    }

    private Rect GetAnchorBounds()
    {
        var host = Window.GetWindow(this)?.Content as Visual;

        if (host is null)
        {
            return new Rect(0, 0, ActualWidth, ActualHeight);
        }

        var origin = CardBorder.TransformToAncestor(host).Transform(new Point(0, 0));
        return new Rect(origin, new Size(CardBorder.ActualWidth, CardBorder.ActualHeight));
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
        DropHint.Visibility = Visibility.Collapsed;
        ResetVisualState();
    }

    private void OnFileDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            return;
        }

        if (DataContext is NoteItem note)
        {
            var files = ((string[])e.Data.GetData(DataFormats.FileDrop)).Where(File.Exists).ToArray();
            var payload = new FileDropPayload(note, files);

            if (AttachFilesCommand?.CanExecute(payload) == true)
            {
                AttachFilesCommand.Execute(payload);
            }
        }

        DropHint.Visibility = Visibility.Collapsed;
        ResetVisualState();
        e.Handled = true;
    }

    private void UpdateFileDragState(DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            return;
        }

        e.Effects = DragDropEffects.Copy;
        DropHint.Visibility = Visibility.Visible;
        LiftTransform.Y = -2;
        CardBorder.SetResourceReference(Border.BorderBrushProperty, "NoteCardHoverBorderBrush");
        e.Handled = true;
    }

    private void ResetVisualState()
    {
        Cursor = Cursors.Hand;
        DragScaleTransform.ScaleX = 1;
        DragScaleTransform.ScaleY = 1;
        DragRotateTransform.Angle = 0;
        LiftTransform.Y = 0;
        CardBorder.Opacity = 1;
        CardContent.Opacity = 1;
        CardContent.Effect = null;
        CardBorder.ClearValue(Border.BorderBrushProperty);
        CardBorder.Effect = null;
    }

    private void ApplyDraggingVisualState()
    {
        Cursor = Cursors.SizeAll;
        DragScaleTransform.ScaleX = 1;
        DragScaleTransform.ScaleY = 1;
        DragRotateTransform.Angle = 0;
        LiftTransform.Y = 0;
        CardBorder.Opacity = 0.75;
        CardContent.Opacity = 1;
        CardContent.Effect = null;
        CardBorder.SetResourceReference(Border.BorderBrushProperty, "NoteCardHoverBorderBrush");
        CardBorder.Effect = new DropShadowEffect
        {
            BlurRadius = 10,
            ShadowDepth = 2,
            Direction = 270,
            Opacity = 0.06
        };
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
        _dragGhostAdorner = new DragGhostAdorner(adornedElement, CardBorder, cursorOffset, IsSticker);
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

    private void FlushDragVisualState()
    {
        UpdateLayout();
        Dispatcher.Invoke(DispatcherPriority.Render, () => { });
    }
}
