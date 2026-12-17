using System.Windows;
using System.Windows.Media;

namespace Sesame.Controls;

/// <summary>
/// Sesame's texture, the counterpart of Kestrel's contour lines: the dial of a vault lock — hairline rings,
/// a ring of ticks with longer marks every fifth, and the small index mark at the top. Drawn in the accent
/// at low strength, behind everything, never hit-testable. Size and place it from XAML.
/// </summary>
internal sealed class DialTexture : FrameworkElement
{
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(DialTexture), new FrameworkPropertyMetadata(Brushes.Teal, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    public DialTexture() => IsHitTestVisible = false;

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size < 10) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        double r = size / 2;
        var thin = new Pen(Stroke, 1.2); thin.Freeze();
        var tick = new Pen(Stroke, 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; tick.Freeze();

        // Rings, tighter toward the centre like a dial's bezel.
        foreach (double f in new[] { 1.0, 0.93, 0.78, 0.62, 0.47, 0.34, 0.22 })
            dc.DrawEllipse(null, thin, c, r * f - 1, r * f - 1);

        // The numbered ring: 100 ticks between 0.78 and 0.93, every fifth longer, every tenth longest.
        for (int i = 0; i < 100; i++)
        {
            double a = i * Math.PI * 2 / 100 - Math.PI / 2;
            double outer = r * 0.91, inner = r * (i % 10 == 0 ? 0.80 : i % 5 == 0 ? 0.835 : 0.865);
            dc.DrawLine(tick, new Point(c.X + Math.Cos(a) * inner, c.Y + Math.Sin(a) * inner), new Point(c.X + Math.Cos(a) * outer, c.Y + Math.Sin(a) * outer));
        }

        // Index mark at the top, just outside the bezel.
        var mark = new StreamGeometry();
        using (var g = mark.Open())
        {
            double w = r * 0.035, top = c.Y - r * 1.0 + 2;
            g.BeginFigure(new Point(c.X - w, top), true, true);
            g.LineTo(new Point(c.X + w, top), true, false);
            g.LineTo(new Point(c.X, top + w * 1.8), true, false);
        }
        mark.Freeze();
        dc.DrawGeometry(Stroke, null, mark);

        // The spindle.
        dc.DrawEllipse(null, thin, c, r * 0.08, r * 0.08);
    }
}
