using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Sesame.Controls;

/// <summary>
/// The few moments that move. Every one is skipped when Windows' animation effects are off,
/// and nothing here ever carries meaning on its own: the state is always shown by text or colour too.
/// </summary>
internal static class Motion
{
    public static bool On => SystemParameters.ClientAreaAnimation;

    private static readonly IEasingFunction Out = new CubicEase { EasingMode = EasingMode.EaseOut };

    /// <summary>Rises into place and fades in.</summary>
    public static void FadeUp(UIElement el, int delayMs = 0, double dy = 12, int ms = 360)
    {
        if (!On) { el.Opacity = 1; return; }
        var t = new TranslateTransform(0, dy);
        el.RenderTransform = t;
        el.Opacity = 0;
        var begin = TimeSpan.FromMilliseconds(delayMs);
        el.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ms)) { BeginTime = begin, EasingFunction = Out });
        t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(dy, 0, TimeSpan.FromMilliseconds(ms)) { BeginTime = begin, EasingFunction = Out });
    }

    /// <summary>Slides in from the side (the rail on unlock).</summary>
    public static void SlideIn(UIElement el, int delayMs = 0, double dx = -24, int ms = 420)
    {
        if (!On) { el.Opacity = 1; return; }
        var t = new TranslateTransform(dx, 0);
        el.RenderTransform = t;
        el.Opacity = 0;
        var begin = TimeSpan.FromMilliseconds(delayMs);
        el.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ms)) { BeginTime = begin, EasingFunction = Out });
        t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dx, 0, TimeSpan.FromMilliseconds(ms)) { BeginTime = begin, EasingFunction = Out });
    }

    /// <summary>"Open sesame": the card grows a little and fades while the light behind it swells.</summary>
    public static void Open(FrameworkElement card, FrameworkElement glow, Action done)
    {
        if (!On) { done(); return; }
        var ms = TimeSpan.FromMilliseconds(340);
        card.RenderTransformOrigin = new Point(0.5, 0.5);
        var s = new ScaleTransform(1, 1);
        card.RenderTransform = s;
        s.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 1.06, ms) { EasingFunction = Out });
        s.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, 1.06, ms) { EasingFunction = Out });
        glow.RenderTransformOrigin = new Point(0.5, 0.5);
        var gs = new ScaleTransform(1, 1);
        glow.RenderTransform = gs;
        gs.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 2.2, ms) { EasingFunction = Out });
        gs.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, 2.2, ms) { EasingFunction = Out });
        var fade = new DoubleAnimation(1, 0, ms) { EasingFunction = Out };
        fade.Completed += (_, _) => done();
        card.BeginAnimation(UIElement.OpacityProperty, fade);
        glow.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0, ms));
    }

    /// <summary>Puts a lock screen back to rest after <see cref="Open"/>.</summary>
    public static void Reset(params FrameworkElement[] els)
    {
        foreach (var el in els)
        {
            el.BeginAnimation(UIElement.OpacityProperty, null);
            el.Opacity = 1;
            el.RenderTransform = Transform.Identity;
        }
    }

    /// <summary>A short "no" shake for a wrong password. The error text says the same thing.</summary>
    public static void Shake(FrameworkElement el)
    {
        if (!On) return;
        var t = new TranslateTransform();
        el.RenderTransform = t;
        var a = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(360) };
        double[] xs = [0, -10, 9, -6, 4, -2, 0];
        for (int i = 0; i < xs.Length; i++)
            a.KeyFrames.Add(new EasingDoubleKeyFrame(xs[i], KeyTime.FromPercent(i / (double)(xs.Length - 1))));
        t.BeginAnimation(TranslateTransform.XProperty, a);
    }

    /// <summary>The light behind the mark breathes, slowly.</summary>
    public static void Breathe(UIElement el)
    {
        if (!On) return;
        var breathe = new DoubleAnimation(0.65, 1, TimeSpan.FromSeconds(3.2))
        {
            AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        Timeline.SetDesiredFrameRate(breathe, 30); // a slow fade looks the same at 30 fps and costs half
        el.BeginAnimation(UIElement.OpacityProperty, breathe);
    }

    /// <summary>A score counts up from zero to its value.</summary>
    public static void CountUp(HealthRing ring, double to, int ms = 900)
    {
        ring.Target = to;
        if (!On) { ring.BeginAnimation(HealthRing.ValueProperty, null); ring.Value = to; return; }
        ring.BeginAnimation(HealthRing.ValueProperty, new DoubleAnimation(0, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Out, FillBehavior = FillBehavior.HoldEnd });
    }
}
