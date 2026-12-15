using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;

namespace Sesame;

/// <summary>Sesame's icon by the clock. Left click opens the window; right click opens a menu in Sesame's own style.</summary>
internal sealed class Tray : IDisposable
{
    private readonly System.Windows.Forms.NotifyIcon _icon;
    private readonly MainWindow _main;
    private TrayMenu? _menu;

    public Tray(MainWindow main)
    {
        _main = main;
        _icon = new System.Windows.Forms.NotifyIcon
        {
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!),
            Text = "Sesame",
            Visible = true,
        };
        _icon.MouseUp += (_, e) =>
        {
            if (e.Button == System.Windows.Forms.MouseButtons.Left) _main.BringToFront();
            else if (e.Button == System.Windows.Forms.MouseButtons.Right) OpenMenu();
        };
    }

    private void OpenMenu()
    {
        _menu?.Close();
        _menu = new TrayMenu(_main);
        _menu.Show();
        _menu.Activate();
    }

    public void Notify(string text) => _icon.ShowBalloonTip(3000, "Sesame", text, System.Windows.Forms.ToolTipIcon.None);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}

/// <summary>Start with Windows (per user, quietly in the tray).</summary>
internal static class Autostart
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool On
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(Key); return k?.GetValue("Sesame") is string; }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(Key);
            if (value) k.SetValue("Sesame", $"\"{Environment.ProcessPath}\" --tray");
            else k.DeleteValue("Sesame", throwOnMissingValue: false);
        }
    }
}

/// <summary>The tray's right-click card. Opens just above the cursor, closes when it loses focus.</summary>
internal sealed class TrayMenu : Window
{
    private bool _closing;

    public TrayMenu(MainWindow main)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        Deactivated += (_, _) => { if (!_closing) Close(); };
        Closing += (_, _) => _closing = true;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };

        var stack = new StackPanel { MinWidth = 200, Margin = new Thickness(4) };

        var head = new DockPanel { Margin = new Thickness(10, 8, 12, 8) };
        var logo = new Image { Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/sesame.png")), Width = 24, Height = 24 };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        head.Children.Add(logo);
        var names = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(Text("Sesame", 13, FontWeights.SemiBold, "TextFillColorPrimaryBrush"));
        names.Children.Add(Text(main.IsUnlocked ? Loc.T($"Open · {main.EntryCount} logins", $"Açık · {main.EntryCount} kayıt") : Loc.T("Locked", "Kilitli"),
            12, FontWeights.Normal, "TextFillColorSecondaryBrush"));
        head.Children.Add(names);
        stack.Children.Add(head);

        stack.Children.Add(Divider());
        stack.Children.Add(Item("", Loc.T("Open Sesame", "Sesame'i aç"), main.BringToFront));
        stack.Children.Add(Item("", Loc.T("Search", "Ara"), main.BringToFront, "Ctrl+Alt+P"));
        stack.Children.Add(Item("", Loc.T("Copy a new password", "Yeni parola kopyala"), main.CopyNewPassword));
        if (main.IsUnlocked) stack.Children.Add(Item("", Loc.T("Lock", "Kilitle"), main.LockNow));
        stack.Children.Add(Divider());
        bool auto = Autostart.On;
        stack.Children.Add(Item("\uE7E8", Loc.T("Start with Windows", "Windows ile başlat"), () => Autostart.On = !auto, auto ? "\uE73E" : ""));
        stack.Children.Add(Divider());
        stack.Children.Add(Item("", Loc.T("Quit", "Çık"), main.Quit));

        var card = new Border
        {
            CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Child = stack, Margin = new Thickness(16),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Opacity = 0.35 },
        };
        card.SetResourceReference(Border.BackgroundProperty, "SolidBackgroundFillColorTertiaryBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        Content = card;

        Loaded += (_, _) =>
        {
            var p = System.Windows.Forms.Control.MousePosition;
            var src = PresentationSource.FromVisual(this);
            double sx = src?.CompositionTarget?.TransformFromDevice.M11 ?? 1, sy = src?.CompositionTarget?.TransformFromDevice.M22 ?? 1;
            var wa = System.Windows.Forms.Screen.FromPoint(p).WorkingArea;
            Left = Math.Min(p.X * sx - ActualWidth + 16, wa.Right * sx - ActualWidth);
            Top = Math.Max(wa.Top * sy, Math.Min(p.Y * sy - ActualHeight + 16, wa.Bottom * sy - ActualHeight));
            if (SystemParameters.ClientAreaAnimation) BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
        };
    }

    private static TextBlock Text(string s, double size, FontWeight weight, string brush)
    {
        var t = new TextBlock { Text = s, FontSize = size, FontWeight = weight, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    private static Border Divider()
    {
        var b = new Border { Height = 1, Margin = new Thickness(4, 3, 4, 3) };
        b.SetResourceReference(Border.BackgroundProperty, "DividerStrokeColorDefaultBrush");
        return b;
    }

    private Button Item(string glyph, string label, Action act, string hint = "")
    {
        var d = new DockPanel();
        var icon = new TextBlock { Text = glyph, FontSize = 14, Width = 26, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        icon.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        d.Children.Add(icon);
        var h = Text(hint, 12, FontWeights.Normal, "TextFillColorSecondaryBrush");
        if (hint.Length == 1) { h.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont"); h.FontSize = 14; h.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextFillColorPrimaryBrush"); }
        h.Margin = new Thickness(24, 0, 0, 0);
        DockPanel.SetDock(h, Dock.Right);
        d.Children.Add(h);
        d.Children.Add(Text(label, 13, FontWeights.Normal, "TextFillColorPrimaryBrush"));
        var b = new Button
        {
            Content = d, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 7, 14, 7),
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Margin = new Thickness(0),
        };
        System.Windows.Automation.AutomationProperties.SetName(b, label);
        b.Click += (_, _) => { if (!_closing) Close(); act(); };
        return b;
    }
}
