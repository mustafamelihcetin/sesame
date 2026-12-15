using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Sesame.Controls;

/// <summary>Sesame's own question box (shared with Kestrel), in the app's look: a rounded card over the window, a tinted icon, the
/// question as a title, the details under it, the safe choice on the right as the main button only when it is
/// the expected one. Same shape as MessageBox.Show, so every call site reads the same.</summary>
public sealed class Dialog : Window
{
    MessageBoxResult _result;

    Dialog(Window? owner, string text, string caption, MessageBoxButton buttons, MessageBoxImage image, MessageBoxResult def, string? yes, string? no)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = owner is null;
        SizeToContent = SizeToContent.WidthAndHeight;
        Title = caption;
        if (owner is { IsVisible: true }) { Owner = owner; WindowStartupLocation = WindowStartupLocation.CenterOwner; }
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;

        // The first paragraph is the question; the rest is detail. A caption other than the app's name is the title.
        var parts = text.Split("\n\n", 2);
        string title = caption != "Sesame" && !string.IsNullOrWhiteSpace(caption) ? caption : parts[0];
        string body = caption != "Sesame" && !string.IsNullOrWhiteSpace(caption) ? text : parts.Length > 1 ? parts[1] : "";

        var (glyph, tone) = image switch
        {
            MessageBoxImage.Warning => ("", "Caution"),
            MessageBoxImage.Error => ("", "Critical"),
            MessageBoxImage.Question => ("", "Accent"),
            _ => ("", "Info"),
        };
        var stack = new StackPanel { Margin = new Thickness(28, 26, 28, 22), MaxWidth = 460 };
        stack.Children.Add(Tile(glyph, tone));
        var t = new TextBlock { Text = title, FontSize = 19, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 16, 0, 0) };
        t.SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");
        stack.Children.Add(t);
        if (body.Length > 0)
        {
            var b = new TextBlock { Text = body, FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), LineHeight = 21 };
            b.SetResourceReference(ForegroundProperty, "TextFillColorSecondaryBrush");
            stack.Children.Add(new ScrollViewer { Content = b, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        }

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 24, 0, 0) };
        (MessageBoxResult r, string label)[] choices = buttons switch
        {
            // Buttons say what they do ("Delete login"), so the choice is clear without reading the text.
            MessageBoxButton.OKCancel => [(MessageBoxResult.Cancel, Loc.T("Cancel", "Vazgeç")), (MessageBoxResult.OK, yes ?? Loc.T("Continue", "Devam et"))],
            MessageBoxButton.YesNo => [(MessageBoxResult.No, no ?? Loc.T("No", "Hayır")), (MessageBoxResult.Yes, yes ?? Loc.T("Yes", "Evet"))],
            MessageBoxButton.YesNoCancel => [(MessageBoxResult.Cancel, Loc.T("Cancel", "Vazgeç")), (MessageBoxResult.No, no ?? Loc.T("No", "Hayır")), (MessageBoxResult.Yes, yes ?? Loc.T("Yes", "Evet"))],
            _ => [(MessageBoxResult.OK, yes ?? Loc.T("OK", "Tamam"))],
        };
        // Escape and closing mean the cautious answer; Enter means the default (or the cautious one when none is given).
        var cautious = choices[0].r;
        _result = buttons == MessageBoxButton.OK ? MessageBoxResult.OK : cautious;
        var primary = def == MessageBoxResult.None ? choices[^1].r : def;
        foreach (var (r, label) in choices)
        {
            var btn = new Button { Content = label, MinWidth = 104, Padding = new Thickness(18, 7, 18, 7), Margin = new Thickness(8, 0, 0, 0), IsDefault = r == primary, IsCancel = r == cautious };
            if (r == choices[^1].r) btn.Style = (Style)Application.Current.FindResource("PrimaryButton");
            System.Windows.Automation.AutomationProperties.SetAutomationId(btn, "Dialog" + r);
            btn.Click += (_, _) => { _result = r; Close(); };
            row.Children.Add(btn);
        }
        stack.Children.Add(row);

        var card = new Border
        {
            CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Child = stack, Margin = new Thickness(24),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 32, ShadowDepth = 8, Opacity = 0.35 },
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1),
        };
        card.SetResourceReference(Border.BackgroundProperty, "SolidBackgroundFillColorTertiaryBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        card.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        Content = card;
        System.Windows.Automation.AutomationProperties.SetName(this, title);

        if (SystemParameters.ClientAreaAnimation)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            Opacity = 0;
            Loaded += (_, _) =>
            {
                BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease });
                var s = (ScaleTransform)card.RenderTransform;
                s.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.96, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
                s.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.96, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
            };
        }
    }

    /// <summary>A 40 px rounded square, tinted with the tone, holding the glyph.</summary>
    static Border Tile(string glyph, string tone)
    {
        var icon = new TextBlock { Text = glyph, FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        icon.SetResourceReference(TextBlock.ForegroundProperty, tone);
        var tile = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(10), HorizontalAlignment = HorizontalAlignment.Left, Child = icon };
        var c = ((SolidColorBrush)Application.Current.FindResource(tone)).Color;
        tile.Background = new SolidColorBrush(Color.FromArgb(0x26, c.R, c.G, c.B));
        return tile;
    }

    public static MessageBoxResult Show(Window? owner, string text, string caption = "Sesame", MessageBoxButton buttons = MessageBoxButton.OK,
        MessageBoxImage image = MessageBoxImage.Information, MessageBoxResult def = MessageBoxResult.None, string? yes = null, string? no = null)
    {
        var d = new Dialog(owner, text, caption, buttons, image, def, yes, no);
        d.ShowDialog();
        return d._result;
    }

    public static MessageBoxResult Show(string text, string caption = "Sesame", MessageBoxButton buttons = MessageBoxButton.OK,
        MessageBoxImage image = MessageBoxImage.Information, MessageBoxResult def = MessageBoxResult.None) =>
        Show(Application.Current?.MainWindow, text, caption, buttons, image, def);
}
