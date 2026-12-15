using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using Sesame;

namespace Sesame.Controls;

/// <summary>A score ring: a quiet track and an arc in the accent colour, the number in the middle.</summary>
public sealed class HealthRing : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(HealthRing), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((HealthRing)d).UpdateName()));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    bool _busy;
    readonly System.Windows.Media.Animation.DoubleAnimation _spin = new(0, 360, TimeSpan.FromSeconds(1.2)) { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever };

    /// <summary>While checking: a quiet spinning arc and no number (a "0" would read as a score).
    /// Still when Windows' animation effects are off.</summary>
    public bool IsBusy
    {
        get => _busy;
        set
        {
            _busy = value;
            var rot = RenderTransform as RotateTransform ?? new RotateTransform();
            RenderTransform = rot;
            RenderTransformOrigin = new Point(0.5, 0.5);
            if (value && SystemParameters.ClientAreaAnimation) rot.BeginAnimation(RotateTransform.AngleProperty, _spin);
            else { rot.BeginAnimation(RotateTransform.AngleProperty, null); rot.Angle = 0; }
            AutomationProperties.SetName(this, value ? Loc.T("Checking", "Kontrol ediliyor") : $"{Value:0} / 100");
            InvalidateVisual();
        }
    }
    public string Caption { get; set; } = "";

    /// <summary>Calm mode for always-visible places (the rail): low scores show in amber, never red.</summary>
    public bool Gentle { get; set; }

    /// <summary>The score the ring is heading for. While the number counts up, the colour is already the final one,
    /// so a good score never flashes red on its way.</summary>
    public double? Target { get; set; }

    /// <summary>One rule for the score colour, used by the ring, the hero light and the rail card.</summary>
    public static string ToneKey(double score) => score >= 75 ? "Success" : score >= 55 ? "Accent" : "Critical";

    public HealthRing() { Width = Height = 132; Focusable = false; }

    void UpdateName() => AutomationProperties.SetName(this, $"{Value:0} / 100");

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight), stroke = size * 0.085;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        double r = size / 2 - stroke / 2 - 1;
        var track = (TryFindResource("SubtleFillColorSecondaryBrush") as Brush) ?? Brushes.Gray;
        string tone = ToneKey(Target ?? Value);
        if (Gentle && tone == "Critical") tone = "Caution";
        var brush = (TryFindResource(tone) as Brush) ?? Brushes.Orange;
        var text = (TryFindResource("TextFillColorPrimaryBrush") as Brush) ?? Brushes.White;
        var sub = (TryFindResource("TextFillColorSecondaryBrush") as Brush) ?? Brushes.Gray;

        dc.DrawEllipse(null, new Pen(track, stroke), c, r, r);
        if (_busy) brush = (TryFindResource("Accent") as Brush) ?? brush;
        double frac = _busy ? 0.22 : Math.Clamp(Value / 100, 0, 0.9999);
        if (frac > 0)
        {
            double a = frac * 2 * Math.PI;
            var start = new Point(c.X, c.Y - r);
            var end = new Point(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a));
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(start, false, false);
                ctx.ArcTo(end, new Size(r, r), 0, frac > 0.5, SweepDirection.Clockwise, true, false);
            }
            dc.DrawGeometry(null, new Pen(brush, stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
        }
        if (_busy) return;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var face = new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var num = new FormattedText(Value.ToString("0"), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size * 0.30, text, dpi);
        dc.DrawText(num, new Point(c.X - num.Width / 2, c.Y - num.Height / 2 - (Caption.Length > 0 ? size * 0.06 : 0)));
        if (Caption.Length > 0)
        {
            var cap = new FormattedText(Caption, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), size * 0.095, sub, dpi);
            dc.DrawText(cap, new Point(c.X - cap.Width / 2, c.Y + num.Height / 2 - size * 0.08));
        }
    }
}
