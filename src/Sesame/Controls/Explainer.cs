using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Sesame.Controls;

/// <summary>One step of an explainer: a small animated scene, a title and a few plain sentences.</summary>
/// <param name="Glyphs">Icons laid out left to right (Segoe Fluent Icons).</param>
/// <param name="Flow">A light travels between the icons, showing where data goes.</param>
/// <param name="Blocked">The last icon is crossed out and the light stops short of it.</param>
internal sealed record Step(string[] Glyphs, string Title, string Body, bool Flow = false, bool Blocked = false, bool Warn = false);

/// <summary>
/// A calm, step-by-step overlay that answers "how does it work / why trust it / what are the risks"
/// right where the question comes up. Esc or the close button leaves; arrows and Enter move.
/// </summary>
internal sealed class Explainer : Grid
{
    private readonly Step[] _steps;
    private readonly Action? _closed;
    private int _i;
    private readonly Canvas _stage = new() { Height = 150, ClipToBounds = true };
    private readonly TextBlock _title = new() { FontSize = 20, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 18, 0, 8) };
    private readonly TextBlock _body = new() { FontSize = 14, LineHeight = 22, TextWrapping = TextWrapping.Wrap, MinHeight = 88 };
    private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _back = new(), _next = new() { MinWidth = 110 };
    private readonly Border _card;

    public Explainer(string heading, Step[] steps, Action? closed = null)
    {
        _steps = steps;
        _closed = closed;
        Background = new SolidColorBrush(Color.FromArgb(0xA6, 0x0C, 0x0F, 0x0E));
        Focusable = true;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        AutomationName(this, heading);

        var close = new Button { Content = new TextBlock { Text = "", FontSize = 12, FontFamily = (FontFamily)Application.Current.FindResource("IconFont") },
                                 Width = 36, Height = 36, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        AutomationName(close, Loc.T("Close", "Kapat"));
        close.Click += (_, _) => Close();
        var head = new TextBlock { Text = heading, FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        head.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        var top = new Grid();
        top.Children.Add(head);
        top.Children.Add(close);

        _back.Content = Loc.T("Back", "Geri");
        _back.Click += (_, _) => Go(_i - 1);
        _next.Style = (Style)Application.Current.FindResource("PrimaryButton");
        _next.Click += (_, _) => { if (_i == _steps.Length - 1) Close(); else Go(_i + 1); };
        var nav = new DockPanel { Margin = new Thickness(0, 20, 0, 0), LastChildFill = false };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(_back);
        buttons.Children.Add(new Border { Width = 8 });
        buttons.Children.Add(_next);
        DockPanel.SetDock(buttons, Dock.Right);
        nav.Children.Add(buttons);
        nav.Children.Add(_dots);

        _body.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        var content = new StackPanel();
        content.Children.Add(top);
        content.Children.Add(_stage);
        content.Children.Add(_title);
        content.Children.Add(_body);
        content.Children.Add(nav);
        _card = new Border
        {
            Width = 540, Padding = new Thickness(28, 20, 28, 24), CornerRadius = new CornerRadius(18),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Child = content, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 48, ShadowDepth = 12, Opacity = 0.4 },
        };
        _card.SetResourceReference(Border.BackgroundProperty, "SolidBackgroundFillColorTertiaryBrush");
        _card.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        _card.BorderThickness = new Thickness(1);
        _card.MouseDown += (_, e) => e.Handled = true; // clicks on the card don't close it
        Children.Add(_card);
        MouseDown += (_, _) => Close();

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            else if (e.Key == Key.Right) { if (_i < _steps.Length - 1) Go(_i + 1); e.Handled = true; }
            else if (e.Key == Key.Left) { if (_i > 0) Go(_i - 1); e.Handled = true; }
        };
        Loaded += (_, _) => { Go(0); FadeIn(_card, 0, 280); _next.Focus(); };
    }

    /// <summary>Shows the explainer over the whole window.</summary>
    public static void Show(Grid root, string heading, Step[] steps, Action? closed = null)
    {
        var ex = new Explainer(heading, steps, closed);
        SetRowSpan(ex, Math.Max(1, root.RowDefinitions.Count));
        SetColumnSpan(ex, Math.Max(1, root.ColumnDefinitions.Count));
        Panel.SetZIndex(ex, 100);
        root.Children.Add(ex);
        Current = ex;
    }

    internal static Explainer? Current { get; private set; }
    internal void GoTo(int i) => Go(i);

    private void Close()
    {
        StopScene();
        if (Parent is Panel p) p.Children.Remove(this);
        _closed?.Invoke();
    }

    private void Go(int i)
    {
        _i = Math.Clamp(i, 0, _steps.Length - 1);
        var s = _steps[_i];
        _title.Text = s.Title;
        _body.Text = s.Body;
        _back.Visibility = _i == 0 ? Visibility.Hidden : Visibility.Visible;
        _next.Content = _i == _steps.Length - 1 ? Loc.T("Got it", "Anladım") : Loc.T("Next", "İleri");
        _dots.Children.Clear();
        for (int d = 0; d < _steps.Length; d++)
        {
            var dot = new Border { Width = d == _i ? 18 : 6, Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 6, 0) };
            dot.SetResourceReference(Border.BackgroundProperty, d == _i ? "Accent" : "ControlStrongFillColorDefaultBrush");
            _dots.Children.Add(dot);
        }
        AutomationName(_card, $"{_i + 1}/{_steps.Length}. {s.Title}. {s.Body}");
        System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(_card)?.RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
        Draw(s);
        // Text only fades: moving text shimmers as it crosses pixel boundaries.
        FadeIn(_title, 80, 260);
        FadeIn(_body, 160, 300);
    }

    private void Draw(Step s)
    {
        StopScene();
        _stage.Children.Clear();
        double w = 484, h = 150, r = 34;
        int n = s.Glyphs.Length;
        var cx = Enumerable.Range(0, n).Select(k => n == 1 ? w / 2 : 70 + k * (w - 140) / (n - 1)).ToArray();
        var accent = (Brush)Application.Current.FindResource(s.Warn ? "Caution" : "Accent");
        var accentColor = (accent as SolidColorBrush)?.Color ?? Colors.Teal;
        bool anim = Motion.On;
        const double Cycle = 2.4; // seconds for the light to run the track

        // The whole scene glides in from the side on every step.
        var slide = new TranslateTransform(anim ? 36 : 0, 0);
        _stage.RenderTransform = slide;
        if (anim)
        {
            Run(slide, TranslateTransform.XProperty, new DoubleAnimation(36, 0, TimeSpan.FromMilliseconds(420)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            Run(_stage, OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(320)));
        }

        if (n > 1)
        {
            var track = new Line { X1 = cx[0] + r, X2 = cx[^1] - r, Y1 = h / 2, Y2 = h / 2, StrokeThickness = 2, StrokeDashArray = [2, 3] };
            track.SetResourceReference(Shape.StrokeProperty, "ControlStrongFillColorDefaultBrush");
            _stage.Children.Add(track);
        }

        var discs = new List<(FrameworkElement disc, double x)>();
        for (int k = 0; k < n; k++)
        {
            bool crossed = s.Blocked && k == n - 1;
            // Ripples: two rings breathing outward, offset in time.
            if (!crossed && anim)
                for (int q = 0; q < 2; q++)
                {
                    var ring = new Ellipse { Width = r * 2, Height = r * 2, Stroke = accent, StrokeThickness = 1.5, Opacity = 0, RenderTransformOrigin = new Point(0.5, 0.5) };
                    var st = new ScaleTransform(1, 1);
                    ring.RenderTransform = st;
                    Canvas.SetLeft(ring, cx[k] - r); Canvas.SetTop(ring, h / 2 - r);
                    _stage.Children.Add(ring);
                    var begin = TimeSpan.FromMilliseconds(600 + q * 1200 + k * 300);
                    var grow = new DoubleAnimation(1, 1.7, TimeSpan.FromSeconds(2.4)) { BeginTime = begin, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
                    Run(st, ScaleTransform.ScaleXProperty, grow);
                    Run(st, ScaleTransform.ScaleYProperty, grow);
                    Run(ring, OpacityProperty, new DoubleAnimation(0.55, 0, TimeSpan.FromSeconds(2.4)) { BeginTime = begin, RepeatBehavior = RepeatBehavior.Forever });
                }

            // Single-icon scenes get a slow orbit with a bright spark on it.
            if (n == 1 && anim)
            {
                var orbit = new Ellipse { Width = r * 2 + 30, Height = r * 2 + 30, Stroke = accent, StrokeThickness = 1.2, StrokeDashArray = [1, 6], Opacity = 0.8, RenderTransformOrigin = new Point(0.5, 0.5) };
                var spark = new Ellipse { Width = 8, Height = 8, Fill = accent, Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = accentColor, BlurRadius = 12, ShadowDepth = 0, Opacity = 1 } };
                var holder = new Canvas { Width = r * 2 + 30, Height = r * 2 + 30, RenderTransformOrigin = new Point(0.5, 0.5) };
                Canvas.SetLeft(spark, (r * 2 + 30) / 2 - 4); Canvas.SetTop(spark, -4);
                holder.Children.Add(orbit); holder.Children.Add(spark);
                var spin = new RotateTransform();
                holder.RenderTransform = spin;
                Canvas.SetLeft(holder, cx[k] - r - 15); Canvas.SetTop(holder, h / 2 - r - 15);
                _stage.Children.Add(holder);
                Run(spin, RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(7)) { RepeatBehavior = RepeatBehavior.Forever });
            }

            var face = new Grid { Width = r * 2, Height = r * 2, RenderTransformOrigin = new Point(0.5, 0.5) };
            var disc = new Ellipse { Fill = Soft(accent, 0x30), Stroke = accent, StrokeThickness = crossed ? 0 : 1.5 };
            if (crossed) disc.SetResourceReference(Shape.FillProperty, "ControlFillColorDefaultBrush");
            var icon = new TextBlock { Text = s.Glyphs[k], FontSize = 28, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                                       FontFamily = (FontFamily)Application.Current.FindResource("IconFont") };
            if (crossed) icon.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorTertiaryBrush"); else icon.Foreground = accent;
            face.Children.Add(disc); face.Children.Add(icon);
            if (crossed)
            {
                var slash = new Line { X1 = 12, Y1 = r * 2 - 12, X2 = r * 2 - 12, Y2 = 12, StrokeThickness = 3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
                slash.SetResourceReference(Shape.StrokeProperty, "Critical");
                face.Children.Add(slash);
            }
            Canvas.SetLeft(face, cx[k] - r); Canvas.SetTop(face, h / 2 - r);
            _stage.Children.Add(face);
            discs.Add((face, cx[k]));

            if (anim)
            {
                // Pop in with a gentle overshoot, one after another.
                var pop = new ScaleTransform(0.5, 0.5);
                var shift = new TranslateTransform();
                face.RenderTransform = new TransformGroup { Children = { pop, shift } };
                face.Opacity = 0;
                var delay = TimeSpan.FromMilliseconds(120 + 110 * k);
                var up = new DoubleAnimation(0.5, 1, TimeSpan.FromMilliseconds(520)) { BeginTime = delay, EasingFunction = new BackEase { Amplitude = 0.45, EasingMode = EasingMode.EaseOut } };
                Run(pop, ScaleTransform.ScaleXProperty, up);
                Run(pop, ScaleTransform.ScaleYProperty, up);
                Run(face, OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { BeginTime = delay });
                if (crossed && s.Flow)
                {
                    // The light hits the wall: the blocked icon shudders each time.
                    var shake = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(Cycle), RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromMilliseconds(700) };
                    foreach (var (t, v) in new[] { (0.0, 0.0), (0.70, 0.0), (0.74, -4.0), (0.78, 4.0), (0.82, -2.0), (0.86, 0.0), (1.0, 0.0) })
                        shake.KeyFrames.Add(new LinearDoubleKeyFrame(v, KeyTime.FromPercent(t)));
                    Run(shift, TranslateTransform.XProperty, shake);
                }
            }
        }

        if (s.Flow && n > 1 && anim)
        {
            var light = new Ellipse { Width = 12, Height = 12, Fill = accent, Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = accentColor, BlurRadius = 18, ShadowDepth = 0, Opacity = 1 } };
            double from = cx[0], to = s.Blocked ? cx[^1] - r - 10 : cx[^1];
            Canvas.SetTop(light, h / 2 - 6);
            Canvas.SetLeft(light, from - 6);
            light.Opacity = 0; // hidden until its run starts
            _stage.Children.Add(light);
            var begin = TimeSpan.FromMilliseconds(700);
            var run = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(Cycle), RepeatBehavior = RepeatBehavior.Forever, BeginTime = begin };
            run.KeyFrames.Add(new LinearDoubleKeyFrame(from - 6, KeyTime.FromPercent(0)));
            run.KeyFrames.Add(new EasingDoubleKeyFrame(to - 6, KeyTime.FromPercent(0.72), new SineEase { EasingMode = EasingMode.EaseInOut }));
            run.KeyFrames.Add(new LinearDoubleKeyFrame(to - 6, KeyTime.FromPercent(1)));
            var fade = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(Cycle), RepeatBehavior = RepeatBehavior.Forever, BeginTime = begin };
            foreach (var (t, v) in new[] { (0.0, 0.0), (0.1, 1.0), (0.72, 1.0), (0.86, 0.0), (1.0, 0.0) })
                fade.KeyFrames.Add(new LinearDoubleKeyFrame(v, KeyTime.FromPercent(t)));
            Run(light, Canvas.LeftProperty, run);
            Run(light, OpacityProperty, fade);

            // Each icon the light reaches lights up for a moment.
            foreach (var (face, x) in discs)
            {
                if (s.Blocked && face == discs[^1].disc) continue;
                double at = Math.Clamp((x - from) / Math.Max(1, to - from), 0, 1) * 0.72;
                var glow = new System.Windows.Media.Effects.DropShadowEffect { Color = accentColor, BlurRadius = 26, ShadowDepth = 0, Opacity = 0 };
                face.Effect = glow;
                var flash = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(Cycle), RepeatBehavior = RepeatBehavior.Forever, BeginTime = begin };
                foreach (var (t, v) in new[] { (0.0, 0.0), (Math.Max(0, at - 0.04), 0.0), (Math.Min(1, at + 0.02), 0.9), (Math.Min(1, at + 0.2), 0.0), (1.0, 0.0) }.OrderBy(p => p.Item1))
                    flash.KeyFrames.Add(new LinearDoubleKeyFrame(v, KeyTime.FromPercent(t)));
                Run(glow, System.Windows.Media.Effects.DropShadowEffect.OpacityProperty, flash);
            }
        }
    }

    // Every animation in the scene, so a step change or closing stops them all (forever-repeating clocks
    // on elements that left the screen would otherwise keep ticking).
    private readonly List<(System.Windows.Media.Animation.IAnimatable target, DependencyProperty prop)> _running = [];

    private void Run(System.Windows.Media.Animation.IAnimatable target, DependencyProperty prop, AnimationTimeline anim)
    {
        if (anim.RepeatBehavior == RepeatBehavior.Forever) Timeline.SetDesiredFrameRate(anim, 40);
        target.BeginAnimation(prop, anim);
        _running.Add((target, prop));
    }

    private void StopScene()
    {
        foreach (var (t, p) in _running) t.BeginAnimation(p, null);
        _running.Clear();
    }

    private static void FadeIn(UIElement el, int delayMs, int ms)
    {
        if (!Motion.On) { el.BeginAnimation(OpacityProperty, null); el.Opacity = 1; return; }
        el.Opacity = 0;
        el.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ms)) { BeginTime = TimeSpan.FromMilliseconds(delayMs), EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
    }

    private static Brush Soft(Brush b, byte alpha) =>
        b is SolidColorBrush s ? new SolidColorBrush(Color.FromArgb(alpha, s.Color.R, s.Color.G, s.Color.B)) : b;

    private static void AutomationName(DependencyObject d, string name) => System.Windows.Automation.AutomationProperties.SetName(d, name);
}
