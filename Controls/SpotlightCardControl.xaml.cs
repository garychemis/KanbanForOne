using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using KanbanForOne.ViewModels;

namespace KanbanForOne.Controls;

public partial class SpotlightCardControl : UserControl
{
    // One reversible timeline keeps the source, scrim and detail in sync, even
    // when Escape reverses an opening card midway through the flight.
    private static readonly DependencyProperty RevealProperty = DependencyProperty.Register(
        "Reveal", typeof(double), typeof(SpotlightCardControl),
        new PropertyMetadata(0d, (d, e) => ((SpotlightCardControl)d).RenderReveal((double)e.NewValue)));

    private readonly CardVisual _task;
    private readonly CardVisual _note;
    private CardVisual? _active;
    private BoardViewModel? _board;
    private UIElement? _previousFocus;
    private int _transition;
    private bool _isClosing;

    public SpotlightCardControl()
    {
        InitializeComponent();
        _task = new CardVisual(TaskShell, TaskDetailContent, TaskDetailTransform);
        _note = new CardVisual(NoteShell, NoteDetailContent, NoteDetailTransform);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetControlTabNavigation(this, KeyboardNavigationMode.Cycle);
    }

    private void OnOverlayMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, OverlaySurface) &&
            !ReferenceEquals(e.OriginalSource, Backdrop))
        {
            return;
        }

        RequestAnimatedClose();
        e.Handled = true;
    }

    private void OnCloseButtonClick(object sender, RoutedEventArgs e)
    {
        RequestAnimatedClose();
        e.Handled = true;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_isClosing)
        {
            e.Handled = true;
            return;
        }

        if (IsPasteShortcut(e) && TryPasteClipboardImage())
        {
            e.Handled = true;
            return;
        }

        if (e.Key != Key.Escape)
        {
            return;
        }

        RequestAnimatedClose();
        e.Handled = true;
    }

    private bool TryPasteClipboardImage()
    {
        if (DataContext is not BoardViewModel viewModel || !viewModel.IsSpotlightEditing)
        {
            return false;
        }

        if (!ClipboardContainsImage())
        {
            return false;
        }

        if (!viewModel.PasteClipboardImageCommand.CanExecute(null))
        {
            return false;
        }

        viewModel.PasteClipboardImageCommand.Execute(null);
        return true;
    }

    private static bool IsPasteShortcut(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        return key == Key.V && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
    }

    private static bool ClipboardContainsImage()
    {
        try
        {
            return Clipboard.ContainsImage();
        }
        catch
        {
            return false;
        }
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true && DataContext is BoardViewModel board)
        {
            _previousFocus = Keyboard.FocusedElement as UIElement;
            _board = board;
            board.PropertyChanged += OnBoardChanged;
            QueueOpen();
            return;
        }

        if (_board is not null)
        {
            _board.PropertyChanged -= OnBoardChanged;
            _board = null;
        }

        ResetTransition();
        var previous = _previousFocus;
        _previousFocus = null;
        if (previous is { IsVisible: true, IsEnabled: true } &&
            Window.GetWindow(this) is { IsActive: true } window && Window.GetWindow(previous) == window)
        {
            previous.Focus();
        }
    }

    private void OnBoardChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Replacing a task with another task need not toggle IsVisible.
        if (_board is { IsSpotlightOpen: true } &&
            e.PropertyName is nameof(BoardViewModel.FocusedTask) or nameof(BoardViewModel.FocusedNote))
        {
            QueueOpen();
        }
    }

    private void ResetTransition()
    {
        ++_transition;
        _isClosing = false;
        if (_active is not null)
        {
            _active.Shell.Opacity = 0;
            _active.Detail.Visibility = Visibility.Collapsed;
            _active = null;
        }
        SetValue(RevealProperty, 0d);
        BeginAnimation(RevealProperty, null);
        Backdrop.Opacity = 0;
    }

    private void QueueOpen()
    {
        ResetTransition();
        var version = _transition;
        Dispatcher.BeginInvoke(() =>
        {
            if (version != _transition || !IsVisible || _board is not { IsSpotlightOpen: true } board)
            {
                return;
            }

            Focus();
            _active = board.IsTaskSpotlightOpen ? _task : _note;
            _active.Shell.Opacity = 1;
            RenderReveal(0);
            AnimateTo(1);

            // Prepare Markdown and attachments behind the travelling cover. A rapid
            // dismissal or navigation invalidates this work before it can steal focus.
            Dispatcher.BeginInvoke(() =>
            {
                if (version != _transition || _active is null) return;
                board.CompleteSpotlightOpen();
                _active.Detail.Visibility = Visibility.Visible;
            }, DispatcherPriority.Loaded);
        }, DispatcherPriority.DataBind);
    }

    private void OnEditorIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not true || sender is not TextBox editor) return;

        var version = _transition;
        Dispatcher.BeginInvoke(() =>
        {
            if (version != _transition || _isClosing || !editor.IsVisible) return;
            editor.Focus();
            editor.CaretIndex = editor.Text.Length;
        }, DispatcherPriority.Input);
    }

    private void RequestAnimatedClose()
    {
        if (_isClosing || _board is not { IsSpotlightOpen: true } board || !board.ConfirmSpotlightClose())
        {
            return;
        }

        ++_transition;
        _isClosing = true;
        Focus();
        AnimateTo(0);
    }

    private void AnimateTo(double target)
    {
        var version = _transition;
        var current = (double)GetValue(RevealProperty);
        var milliseconds = Math.Abs(target - current) * (target == 1 ? 235 : 185);

        void Finish()
        {
            if (version != _transition) return;
            SetValue(RevealProperty, target);
            BeginAnimation(RevealProperty, null);
            if (_isClosing) _board?.CompleteSpotlightClose();
        }

        if (!SystemParameters.ClientAreaAnimation || milliseconds < 16)
        {
            Finish();
            return;
        }

        var animation = new DoubleAnimation(current, target, TimeSpan.FromMilliseconds(milliseconds));
        animation.Completed += (_, _) => Finish();
        BeginAnimation(RevealProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private void RenderReveal(double progress)
    {
        if (_active is not { } card || _board is not { } board) return;

        // Only the paper changes shape. Text appears at 1:1 scale, then moves
        // the last few pixels with the paper. Closing plays the same path back.
        const double unfolded = 0.60;
        var travel = EaseOut(progress / 0.72);
        var size = EaseOut(progress / unfolded);
        var content = EaseOut((progress - unfolded) / (1 - unfolded));
        var width = Math.Max(1, board.SpotlightWidth);
        var height = Math.Max(1, board.SpotlightHeight);

        // Read the live target on every frame. Canvas position and dimensions
        // stay bound to the view model when the window is resized or maximized.
        card.Scale.ScaleX = 1 + (board.SpotlightSourceWidth / width - 1) * (1 - size);
        card.Scale.ScaleY = 1 + (board.SpotlightSourceHeight / height - 1) * (1 - size);
        card.Offset.X = (board.SpotlightSourceLeft - board.SpotlightLeft) * (1 - travel);
        card.Offset.Y = (board.SpotlightSourceTop - board.SpotlightTop) * (1 - travel);
        card.Detail.Opacity = content;
        card.DetailOffset.Y = 5 * (1 - content);
        card.Detail.IsHitTestVisible = !_isClosing && progress >= 1;
        Backdrop.Opacity = EaseOut(progress);
    }

    private static double EaseOut(double progress)
    {
        var remaining = 1 - Math.Clamp(progress, 0, 1);
        return 1 - remaining * remaining;
    }

    private sealed class CardVisual
    {
        public CardVisual(Border shell, FrameworkElement detail, TranslateTransform detailOffset)
        {
            Shell = shell;
            Detail = detail;
            DetailOffset = detailOffset;
            shell.RenderTransform = new TransformGroup { Children = { Scale, Offset } };
        }

        public Border Shell { get; }
        public FrameworkElement Detail { get; }
        public TranslateTransform DetailOffset { get; }
        public ScaleTransform Scale { get; } = new();
        public TranslateTransform Offset { get; } = new();
    }
}
