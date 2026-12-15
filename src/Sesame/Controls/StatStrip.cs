using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Sesame.Controls;

/// <summary>Colour roles for a stat or an icon tile; each maps to a status brush in Tokens.xaml.</summary>
public enum Tone { Accent, Success, Info, Caution, Critical, Neutral }

/// <summary>One figure at the top of a page: a tinted icon tile, the number, what it counts,
/// and optionally how full it is (0–1) as a thin bar.</summary>
public sealed record Stat(string Glyph, string Value, string Label, Tone Tone = Tone.Accent, double? Fraction = null);

/// <summary>A page's key figures as small tiles: a tinted icon, the number, what it counts. A warning figure gets its colour.</summary>
public sealed class StatStrip : WrapPanel
{
    public StatStrip()
    {
        Margin = new Thickness(0, 14, -10, -10); // tiles carry a 10 px right/bottom gap; the negative margin keeps the row flush with the content edges
        SizeChanged += (_, _) => Fit();
    }

    public void Set(IReadOnlyList<Stat> stats)
    {
        Children.Clear();
        Visibility = stats.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        var res = Application.Current;
        for (int i = 0; i < stats.Count; i++)
        {
            var s = stats[i];
            bool warn = s.Tone is Tone.Caution or Tone.Critical && s.Value is not ("0" or "0/0");
            var text = new StackPanel { Margin = new Thickness(12, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock
            {
                Text = s.Value, FontSize = 20, FontWeight = FontWeights.SemiBold,
                Foreground = warn ? BrushFor(s.Tone) : res.TryFindResource("TextFillColorPrimaryBrush") as Brush,
            });
            text.Children.Add(new TextBlock { Text = s.Label, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = res.TryFindResource("TextFillColorSecondaryBrush") as Brush });
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Tile(s.Glyph, warn ? s.Tone : s.Tone is Tone.Caution or Tone.Critical ? Tone.Neutral : s.Tone, 34));
            row.Children.Add(text);
            UIElement body = row;
            if (s.Fraction is double f)
            {
                // The tile's share of the whole, as a thin bar in its tone: replaces a separate split bar.
                var track = new Grid { Height = 4, Margin = new Thickness(0, 10, 0, 0) };
                var bg = new Border { CornerRadius = new CornerRadius(2) };
                bg.SetResourceReference(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");
                track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Clamp(f, 0, 1), GridUnitType.Star) });
                track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - Math.Clamp(f, 0, 1), GridUnitType.Star) });
                track.Children.Add(bg); Grid.SetColumnSpan(bg, 2);
                if (f > 0) track.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = BrushFor(s.Tone == Tone.Neutral ? Tone.Neutral : s.Tone) });
                var stack = new StackPanel();
                stack.Children.Add(row); stack.Children.Add(track);
                body = stack;
            }
            var card = new Border
            {
                Child = body, Padding = new Thickness(12, 10, 14, 10), Margin = new Thickness(0, 0, 10, 10),
                CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1),
            };
            card.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
            System.Windows.Automation.AutomationProperties.SetName(card, $"{s.Value} {s.Label}");
            Children.Add(card);
        }
        Fit();
    }

    /// <summary>Equal-width tiles: all on one row when they fit (min 170 px), otherwise an even grid, never 3 + 1.</summary>
    void Fit()
    {
        int n = Children.Count;
        if (n == 0 || ActualWidth <= 0) return;
        int cols = Math.Max(1, Math.Min(n, (int)(ActualWidth / 180)));
        if (cols < n && n % cols != 0 && cols > 2 && n % 2 == 0) cols = 2;
        if (cols < n && n == 4 && cols == 3) cols = 2;
        double w = Math.Floor(ActualWidth / cols) - 10;
        foreach (FrameworkElement c in Children) c.Width = w;
    }

    public static Brush BrushFor(Tone t) =>
        Application.Current.TryFindResource(t switch
        {
            Tone.Success => "Success", Tone.Info => "Info", Tone.Caution => "Caution", Tone.Critical => "Critical",
            Tone.Neutral => "TextFillColorSecondaryBrush", _ => "Accent",
        }) as Brush ?? Brushes.Gray;

    /// <summary>A rounded square with a soft tint of the tone and the glyph in full colour.</summary>
    public static Border Tile(string glyph, Tone tone, double size = 36)
    {
        var fg = BrushFor(tone);
        var bg = fg is SolidColorBrush s ? new SolidColorBrush(s.Color) { Opacity = 0.16 } : Brushes.Transparent;
        return new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size / 4.5), Background = bg,
            Child = new TextBlock
            {
                Text = glyph, Foreground = fg, FontSize = size * 0.47, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, FontFamily = (FontFamily)Application.Current.FindResource("IconFont"),
            },
        };
    }
}
