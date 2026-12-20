using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace KanbanForOne.Controls;

public partial class TaskCardControl
{
    private static readonly CubicEase EaseOut = new() { EasingMode = EasingMode.EaseOut };
    private const double RestDepth = 2;
    private const double RestOpacity = .27;
    private bool _hasMotion;
    private bool _raised;

    static TaskCardControl() => EaseOut.Freeze();

    private void UpdateMotion()
    {
        if (_isDraggingCard || !IsLoaded) return;

        var file = DropHint.Visibility == Visibility.Visible;
        var hot = IsMouseOver || IsKeyboardFocusWithin || file;
        var motion = SystemParameters.ClientAreaAnimation;
        var duration = !motion ? 0 : _pressedHere ? 65 : hot ? 155 : 190;
        var raised = hot && !_pressedHere && !file;
        _raised = raised;
        _hasMotion = true;

        var lift = raised && motion ? 3 : 0;
        var scale = _pressedHere && motion ? .99 : 1;
        Transition(PressScale, ScaleTransform.ScaleXProperty, scale, duration);
        Transition(PressScale, ScaleTransform.ScaleYProperty, scale, duration);
        Transition(LiftTransform, TranslateTransform.YProperty, -lift, duration);
        // Keep the bottom edge anchored to the board while the face rises.
        Transition(PaperDepth, TranslateTransform.YProperty, _pressedHere && motion ? 1 : RestDepth + lift, duration);
        Transition(PaperSide, OpacityProperty, raised ? .48 : RestOpacity, duration);
        Transition(CardOutline, OpacityProperty, hot && !file ? .78 : 0, duration);
        if (!IsCompact && PriorityTab.Visibility == Visibility.Visible)
        {
            // Animate the badge behind the bars so the small label stays sharp.
            Transition(TabScale, ScaleTransform.ScaleXProperty, raised && motion ? 1.06 : 1, duration);
            Transition(TabScale, ScaleTransform.ScaleYProperty, raised && motion ? 1.09 : 1, duration);
        }
        if (DoneSeal.Visibility == Visibility.Visible)
            SizeSeal(raised && motion ? 1.1 : 1, duration);
        if (_pressedHere) LandingRim.BeginAnimation(OpacityProperty, null);
    }

    private void SizeSeal(double size, int duration)
    {
        Transition(SealScale, ScaleTransform.ScaleXProperty, size, duration);
        Transition(SealScale, ScaleTransform.ScaleYProperty, size, duration);
    }

    internal void SlideFrom(double deltaY)
    {
        // Capture only the displacement. As soon as this card is touched, its hover takes over.
        if (!SystemParameters.ClientAreaAnimation || _pressedHere || _isDraggingCard || Math.Abs(deltaY) < 1) return;
        _hasMotion = true;
        var rest = (double)LiftTransform.GetAnimationBaseValue(TranslateTransform.YProperty);
        LiftTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(
            rest + Math.Clamp(deltaY, -48, 180), rest, TimeSpan.FromMilliseconds(215))
        {
            EasingFunction = EaseOut, FillBehavior = FillBehavior.Stop
        });
    }

    internal void PlayLanding()
    {
        if (!SystemParameters.ClientAreaAnimation || _pressedHere || !IsLoaded) return;
        _hasMotion = true;
        var rest = (double)LiftTransform.GetAnimationBaseValue(TranslateTransform.YProperty);
        var settle = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        settle.KeyFrames.Add(new LinearDoubleKeyFrame(-5, TimeSpan.Zero));
        settle.KeyFrames.Add(new EasingDoubleKeyFrame(rest + 1.5, TimeSpan.FromMilliseconds(120), EaseOut));
        settle.KeyFrames.Add(new EasingDoubleKeyFrame(rest, TimeSpan.FromMilliseconds(285), EaseOut));
        LiftTransform.BeginAnimation(TranslateTransform.YProperty, settle);
        if (DoneSeal.Visibility == Visibility.Visible)
        {
            var stamp = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
            stamp.KeyFrames.Add(new LinearDoubleKeyFrame(.55, TimeSpan.Zero));
            stamp.KeyFrames.Add(new EasingDoubleKeyFrame(1.18, TimeSpan.FromMilliseconds(180), EaseOut));
            stamp.KeyFrames.Add(new EasingDoubleKeyFrame(_raised ? 1.1 : 1, TimeSpan.FromMilliseconds(340), EaseOut));
            SealScale.BeginAnimation(ScaleTransform.ScaleXProperty, stamp);
            SealScale.BeginAnimation(ScaleTransform.ScaleYProperty, stamp);
        }
        CardBorder.BeginAnimation(OpacityProperty, new DoubleAnimation(.4, 1, TimeSpan.FromMilliseconds(155))
        {
            FillBehavior = FillBehavior.Stop, EasingFunction = EaseOut
        });
        LandingRim.BeginAnimation(OpacityProperty, new DoubleAnimation(.92, 0, TimeSpan.FromMilliseconds(520))
        {
            FillBehavior = FillBehavior.Stop,
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private void ResetMotion()
    {
        // Virtualized containers may immediately be rebound to a different task.
        if (!_hasMotion) return;
        _hasMotion = false;
        _raised = false;
        SizeSeal(1, 0);
        Transition(TabScale, ScaleTransform.ScaleXProperty, 1, 0);
        Transition(TabScale, ScaleTransform.ScaleYProperty, 1, 0);
        Transition(PressScale, ScaleTransform.ScaleXProperty, 1, 0);
        Transition(PressScale, ScaleTransform.ScaleYProperty, 1, 0);
        Transition(LiftTransform, TranslateTransform.YProperty, 0, 0);
        Transition(PaperDepth, TranslateTransform.YProperty, RestDepth, 0);
        Transition(PaperSide, OpacityProperty, RestOpacity, 0);
        Transition(CardOutline, OpacityProperty, 0, 0);
        CardBorder.BeginAnimation(OpacityProperty, null);
        LandingRim.BeginAnimation(OpacityProperty, null);
    }

    private static void Transition<T>(T target, DependencyProperty property, double value, int ms)
        where T : DependencyObject, IAnimatable
    {
        var current = (double)target.GetValue(property);
        target.SetValue(property, value);
        target.BeginAnimation(property, ms == 0 || Math.Abs(current - value) < .001 ? null :
            new DoubleAnimation(current, value, TimeSpan.FromMilliseconds(ms))
            {
                EasingFunction = EaseOut, FillBehavior = FillBehavior.Stop
            });
    }
}
