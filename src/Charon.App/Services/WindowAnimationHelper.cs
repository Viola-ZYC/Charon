using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Charon.App.Services;

/// <summary>
/// Unified smooth motion helpers for all Charon windows, dialogs, and overlays.
/// </summary>
public static class WindowAnimationHelper
{
    public static readonly IEasingFunction EaseOut = new CubicEase { EasingMode = EasingMode.EaseOut };
    public static readonly IEasingFunction EaseIn = new CubicEase { EasingMode = EasingMode.EaseIn };

    public static void AnimateDialogOpen(
        FrameworkElement frame,
        ScaleTransform scale,
        TranslateTransform translate,
        int durationMs = 170,
        double startScale = 0.94,
        double startOffsetY = 10)
    {
        var dur = TimeSpan.FromMilliseconds(durationMs);

        frame.BeginAnimation(UIElement.OpacityProperty, null);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        translate.BeginAnimation(TranslateTransform.YProperty, null);

        frame.Opacity = 0.0;
        scale.ScaleX = startScale;
        scale.ScaleY = startScale;
        translate.Y = startOffsetY;

        frame.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, 1.0, dur) { EasingFunction = EaseOut });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(startScale, 1.0, dur) { EasingFunction = EaseOut });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(startScale, 1.0, dur) { EasingFunction = EaseOut });
        translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(startOffsetY, 0.0, dur) { EasingFunction = EaseOut });
    }

    public static async Task AnimateDialogCloseAsync(
        FrameworkElement frame,
        ScaleTransform scale,
        TranslateTransform translate,
        int durationMs = 130,
        double endScale = 0.94,
        double endOffsetY = 8)
    {
        var dur = TimeSpan.FromMilliseconds(durationMs);

        frame.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(frame.Opacity, 0.0, dur) { EasingFunction = EaseIn });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(scale.ScaleX, endScale, dur) { EasingFunction = EaseIn });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(scale.ScaleY, endScale, dur) { EasingFunction = EaseIn });
        translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(translate.Y, endOffsetY, dur) { EasingFunction = EaseIn });

        await Task.Delay(durationMs + 10);
    }

    public static void AnimateOverlayShow(UIElement element, int durationMs = 130)
    {
        element.BeginAnimation(UIElement.OpacityProperty, null);
        if (element.Visibility != Visibility.Visible)
        {
            element.Opacity = 0.0;
            element.Visibility = Visibility.Visible;
        }

        var dur = TimeSpan.FromMilliseconds(durationMs);
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(element.Opacity, 1.0, dur) { EasingFunction = EaseOut });
    }

    public static void AnimateOverlayHide(UIElement element, int durationMs = 115)
    {
        if (element.Visibility != Visibility.Visible)
            return;

        var anim = new DoubleAnimation(element.Opacity, 0.0, TimeSpan.FromMilliseconds(durationMs))
        {
            EasingFunction = EaseIn
        };
        anim.Completed += (_, _) =>
        {
            if (element.Opacity <= 0.02)
                element.Visibility = Visibility.Collapsed;
        };
        element.BeginAnimation(UIElement.OpacityProperty, anim);
    }
}
