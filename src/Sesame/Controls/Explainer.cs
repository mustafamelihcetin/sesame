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
        Loaded += (_, _) => { Go(0); Motion.FadeUp(_card, 0, 16, 380); _next.Focus(); };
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
        Motion.FadeUp(_title, 60, 8, 300);
        Motion.FadeUp(_body, 140, 8, 300);
    }

    private void Draw(Step s)
    {
        _stage.Children.Clear();
        double w = 484, h = 150, r = 34;
        int n = s.Glyphs.Length;
        var centers = Enumerable.Range(0, n).Select(k => n == 1 ? w / 2 : 70 + k * (w - 140) / (n - 1)).ToArray();
        var accent = (Brush)Application.Current.FindResource(s.Warn ? "Caution" : "Accent");

        // Track between the icons.
        if (n > 1)
        {
            var track = new Line { X1 = centers[0], X2 = centers[^1], Y1 = h / 2, Y2 = h / 2, StrokeThickness = 2, StrokeDashArray = [2, 3] };
            track.SetResourceReference(Shape.StrokeProperty, "ControlStrongFillColorDefaultBrush");
            _stage.Children.Add(track);
        }

        for (int k = 0; k < n; k++)
        {
            bool crossed = s.Blocked && k == n - 1;
            var halo = new Ellipse { Width = r * 2 + 24, Height = r * 2 + 24, Fill = Soft(accent, (byte)(crossed ? 0x00 : 0x22)) };
            Canvas.SetLeft(halo, centers[k] - r - 12); Canvas.SetTop(halo, h / 2 - r - 12);
            var disc = new Ellipse { Width = r * 2, Height = r * 2, Fill = Soft(accent, 0x33), Stroke = accent, StrokeThickness = crossed ? 0 : 1.5 };
            if (crossed) disc.SetResourceReference(Shape.FillProperty, "ControlFillColorDefaultBrush");
            Canvas.SetLeft(disc, centers[k] - r); Canvas.SetTop(disc, h / 2 - r);
            var icon = new TextBlock { Text = s.Glyphs[k], FontSize = 28, Width = r * 2, TextAlignment = TextAlignment.Center, FontFamily = (FontFamily)Application.Current.FindResource("IconFont") };
            if (crossed) icon.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorTertiaryBrush"); else icon.Foreground = accent;
            Canvas.SetLeft(icon, centers[k] - r); Canvas.SetTop(icon, h / 2 - 16);
            _stage.Children.Add(halo); _stage.Children.Add(disc); _stage.Children.Add(icon);
            if (crossed)
            {
                var slash = new Line { X1 = centers[k] - r + 10, Y1 = h / 2 + r - 10, X2 = centers[k] + r - 10, Y2 = h / 2 - r + 10, StrokeThickness = 3, StrokeEndLineCap = PenLineCap.Round, StrokeStartLineCap = PenLineCap.Round };
                slash.SetResourceReference(Shape.StrokeProperty, "Critical");
                _stage.Children.Add(slash);
            }
            if (Motion.On && !crossed) Pulse(halo, k * 250);
            Motion.FadeUp(disc, 80 * k, 10, 340); Motion.FadeUp(icon, 80 * k, 10, 340);
        }

        if (s.Flow && n > 1 && Motion.On)
        {
            var light = new Ellipse { Width = 12, Height = 12, Fill = accent, Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Colors.White, BlurRadius = 14, ShadowDepth = 0, Opacity = 0.7 } };
            Canvas.SetTop(light, h / 2 - 6);
            _stage.Children.Add(light);
            // The light runs to the end, or stops short of a blocked destination and fades.
            double from = centers[0] + r, to = s.Blocked ? centers[^1] - r - 22 : centers[^1] - r - 6;
            var run = new DoubleAnimation(from, to, TimeSpan.FromSeconds(1.6)) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
            var fade = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever, Duration = TimeSpan.FromSeconds(1.6) };
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(0)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromPercent(0.15)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromPercent(0.8)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1)));
            light.BeginAnimation(Canvas.LeftProperty, run);
            light.BeginAnimation(OpacityProperty, fade);
        }
    }

    private static void Pulse(UIElement el, int delayMs)
    {
        var a = new DoubleAnimation(0.35, 1, TimeSpan.FromSeconds(1.4)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromMilliseconds(delayMs), EasingFunction = new SineEase() };
        el.BeginAnimation(OpacityProperty, a);
    }

    private static Brush Soft(Brush b, byte alpha) =>
        b is SolidColorBrush s ? new SolidColorBrush(Color.FromArgb(alpha, s.Color.R, s.Color.G, s.Color.B)) : b;

    private static void AutomationName(DependencyObject d, string name) => System.Windows.Automation.AutomationProperties.SetName(d, name);
}
