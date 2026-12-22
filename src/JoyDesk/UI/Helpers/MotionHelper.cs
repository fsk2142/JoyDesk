using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace JoyDesk.UI.Helpers;

/// <summary>
/// Centralized Fluent 2 / macOS motion helpers (overlay spring-fade, gliding tab indicator,
/// GPU-accelerated progress bar, pill pop-bounce, and frame-rate-capped ambient breathing pulse).
/// Honors Windows Reduced Motion (SystemParameters.ClientAreaAnimation) and guards overlay close races.
/// </summary>
internal static class MotionHelper
{
    internal static readonly CubicEase CubicOut = Freeze(new CubicEase { EasingMode = EasingMode.EaseOut });
    internal static readonly CubicEase CubicInOut = Freeze(new CubicEase { EasingMode = EasingMode.EaseInOut });
    internal static readonly QuadraticEase QuadOut = Freeze(new QuadraticEase { EasingMode = EasingMode.EaseOut });
    internal static readonly QuadraticEase QuadIn = Freeze(new QuadraticEase { EasingMode = EasingMode.EaseIn });
    internal static readonly SineEase SineInOut = Freeze(new SineEase { EasingMode = EasingMode.EaseInOut });
    internal static readonly BackEase BackOut = Freeze(new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 });

    private static readonly ConditionalWeakTable<UIElement, StrongBox<int>> OverlayGenerations = new();

    internal static bool ReducedMotion => !SystemParameters.ClientAreaAnimation;

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    private static int NextOverlayGeneration(UIElement overlay)
    {
        var box = OverlayGenerations.GetOrCreateValue(overlay);
        return ++box.Value;
    }

    private static int CurrentOverlayGeneration(UIElement overlay) =>
        OverlayGenerations.TryGetValue(overlay, out var box) ? box.Value : 0;

    public static void FadeIn(UIElement element, int durationMs = 180)
    {
        if (ReducedMotion)
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = 1.0;
            return;
        }
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(durationMs)) { EasingFunction = CubicOut });
    }

    public static void SlideFadeX(UIElement element, TranslateTransform transform, double fromX, int durationMs = 110, double fromOpacity = 0.65)
    {
        if (ReducedMotion)
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            transform.BeginAnimation(TranslateTransform.XProperty, null);
            element.Opacity = 1.0;
            transform.X = 0;
            return;
        }
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(fromOpacity, 1.0, TimeSpan.FromMilliseconds(Math.Max(60, durationMs - 10))) { EasingFunction = CubicOut });
        transform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(fromX, 0, TimeSpan.FromMilliseconds(durationMs)) { EasingFunction = CubicOut });
    }

    public static void SlideFadeY(UIElement element, TranslateTransform transform, double fromY, int durationMs = 175, double fromOpacity = 0.0)
    {
        if (ReducedMotion)
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            transform.BeginAnimation(TranslateTransform.YProperty, null);
            element.Opacity = 1.0;
            transform.Y = 0;
            return;
        }
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(fromOpacity, 1.0, TimeSpan.FromMilliseconds(Math.Max(70, durationMs - 15))) { EasingFunction = CubicOut });
        transform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(fromY, 0, TimeSpan.FromMilliseconds(durationMs)) { EasingFunction = CubicOut });
    }

    public static void OverlayOpen(UIElement overlay, ScaleTransform cardScale, TranslateTransform cardSlide)
    {
        NextOverlayGeneration(overlay);
        overlay.BeginAnimation(UIElement.OpacityProperty, null);
        cardSlide.BeginAnimation(TranslateTransform.YProperty, null);
        cardScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        cardScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        overlay.Visibility = Visibility.Visible;

        if (ReducedMotion)
        {
            overlay.Opacity = 1.0;
            cardSlide.Y = 0;
            cardScale.ScaleX = 1.0;
            cardScale.ScaleY = 1.0;
            return;
        }

        overlay.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)) { EasingFunction = CubicOut });
        cardSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(190)) { EasingFunction = CubicOut });
        cardScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.96, 1.0, TimeSpan.FromMilliseconds(190)) { EasingFunction = CubicOut });
        cardScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.96, 1.0, TimeSpan.FromMilliseconds(190)) { EasingFunction = CubicOut });
    }

    public static void OverlayClose(UIElement overlay, ScaleTransform cardScale, TranslateTransform cardSlide)
    {
        if (overlay.Visibility != Visibility.Visible) return;
        int gen = NextOverlayGeneration(overlay);

        if (ReducedMotion)
        {
            overlay.BeginAnimation(UIElement.OpacityProperty, null);
            cardSlide.BeginAnimation(TranslateTransform.YProperty, null);
            cardScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            cardScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            overlay.Opacity = 0;
            overlay.Visibility = Visibility.Collapsed;
            return;
        }

        var fade = new DoubleAnimation(overlay.Opacity, 0, TimeSpan.FromMilliseconds(115)) { EasingFunction = QuadIn };
        fade.Completed += (_, _) =>
        {
            if (CurrentOverlayGeneration(overlay) == gen)
                overlay.Visibility = Visibility.Collapsed;
        };
        overlay.BeginAnimation(UIElement.OpacityProperty, fade);
        cardSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, 6, TimeSpan.FromMilliseconds(115)) { EasingFunction = QuadIn });
        cardScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, 0.97, TimeSpan.FromMilliseconds(115)) { EasingFunction = QuadIn });
        cardScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, 0.97, TimeSpan.FromMilliseconds(115)) { EasingFunction = QuadIn });
    }

    public static void GlideX(TranslateTransform transform, double targetX, int durationMs = 150)
    {
        if (ReducedMotion)
        {
            transform.BeginAnimation(TranslateTransform.XProperty, null);
            transform.X = targetX;
            return;
        }
        transform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(targetX, TimeSpan.FromMilliseconds(durationMs)) { EasingFunction = CubicOut });
    }

    public static void SmoothScaleX(ScaleTransform scale, double targetRatio, int durationMs = 200)
    {
        double clamped = Math.Clamp(targetRatio, 0.0, 1.0);
        if (ReducedMotion)
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.ScaleX = clamped;
            return;
        }
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(clamped, TimeSpan.FromMilliseconds(durationMs)) { EasingFunction = CubicOut });
    }

    public static void SmoothWidth(FrameworkElement bar, double targetWidth, int durationMs = 220)
    {
        if (ReducedMotion)
        {
            bar.BeginAnimation(FrameworkElement.WidthProperty, null);
            bar.Width = targetWidth;
            return;
        }
        bar.BeginAnimation(FrameworkElement.WidthProperty, new DoubleAnimation(targetWidth, TimeSpan.FromMilliseconds(durationMs)) { EasingFunction = CubicOut });
    }

    public static void PopBounce(ScaleTransform scale)
    {
        if (ReducedMotion) return;
        var anim = new DoubleAnimationUsingKeyFrames();
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(1.09, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(90)), CubicOut));
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(190)), CubicInOut));
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
    }

    public static void SetBreathingPulse(UIElement halo, ScaleTransform scale, bool active)
    {
        if (active && !ReducedMotion)
        {
            var dur = TimeSpan.FromMilliseconds(1900);
            var sx = new DoubleAnimation(1.0, 2.35, dur) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = QuadOut };
            var sy = new DoubleAnimation(1.0, 2.35, dur) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = QuadOut };
            var op = new DoubleAnimation(0.55, 0.0, dur) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = QuadOut };
            Timeline.SetDesiredFrameRate(sx, 24);
            Timeline.SetDesiredFrameRate(sy, 24);
            Timeline.SetDesiredFrameRate(op, 24);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
            halo.BeginAnimation(UIElement.OpacityProperty, op);
        }
        else
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            halo.BeginAnimation(UIElement.OpacityProperty, null);
            halo.Opacity = 0;
        }
    }
}
