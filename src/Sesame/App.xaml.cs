using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using Sesame.Bridge;
using Microsoft.Win32;

namespace Sesame;

public partial class App : Application
{
    private Mutex? _single;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Guarded = ProcessGuard.Apply(); // other programs can't read Sesame's memory

        // Chrome starts us as its native-messaging host: no window, just relay.
        if (e.Args.Length > 0 && e.Args[0].StartsWith("chrome-extension://", StringComparison.Ordinal))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            NativeHost.Run(e.Args[0]);
            Shutdown();
            return;
        }

        // Design review: render pages of a throwaway vault to PNGs, off-screen, then exit.
        if (e.Args.Length >= 2 && e.Args[0] == "--qa-render" && Environment.GetEnvironmentVariable("SESAME_DIR") is { Length: > 0 })
        {
            ApplyPalette();
            Dispatcher.BeginInvoke(async () => { try { await Qa.RunAsync(e.Args[1], false); } finally { Shutdown(); } });
            return;
        }

        // One Sesame per user: a second launch brings the first to the front.
        _single = new Mutex(true, "Local\\Sesame-" + Environment.UserName, out bool first);
        if (!first)
        {
            Pipe.Ask(JsonSerializer.SerializeToUtf8Bytes(new JsonObject { ["origin"] = "local" }));
            Shutdown();
            return;
        }

        ApplyPalette();
        SystemEvents.UserPreferenceChanged += (_, _) => Dispatcher.Invoke(ApplyPalette);
        var main = new MainWindow();
        MainWindow = main;
        // Started with Windows: wait quietly in the tray.
        if (!e.Args.Contains("--tray")) main.Show();
        // The installer's last page can open Sesame straight into the Chrome extension guide.
        if (e.Args.Contains("--chrome-guide")) main.Dispatcher.BeginInvoke(main.GuideExtension, System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    private void ApplyPalette()
    {
        bool hc = SystemParameters.HighContrast;
        bool light = IsLightTheme();
        Color accent = hc ? SystemColors.HighlightColor : light ? Color.FromRgb(0x1F, 0x6F, 0x68) : Color.FromRgb(0x4F, 0xB3, 0xA9);
        Set("Accent", accent);
        Set("AccentSoft", Color.FromArgb(0x33, accent.R, accent.G, accent.B));
        Set("Success", hc ? SystemColors.WindowTextColor : light ? Color.FromRgb(0x0F, 0x7B, 0x45) : Color.FromRgb(0x4C, 0xC3, 0x8A));
        Set("Caution", hc ? SystemColors.WindowTextColor : light ? Color.FromRgb(0x9A, 0x5B, 0x0B) : Color.FromRgb(0xF2, 0xA9, 0x3B));
        Set("Critical", hc ? SystemColors.WindowTextColor : light ? Color.FromRgb(0xC4, 0x2B, 0x1C) : Color.FromRgb(0xFF, 0x7A, 0x6E));
        Set("Info", hc ? SystemColors.WindowTextColor : light ? Color.FromRgb(0x00, 0x5F, 0xB8) : Color.FromRgb(0x6E, 0xB6, 0xFF));
        // Fluent controls (check boxes, sliders, focus lines) take the brand teal, not the Windows accent colour.
        if (!hc)
        {
            Color strong = light ? Color.FromRgb(0x1F, 0x6F, 0x68) : Color.FromRgb(0x4F, 0xB3, 0xA9);
            foreach (var key in new[] { "AccentFillColorDefaultBrush", "AccentTextFillColorPrimaryBrush", "AccentTextFillColorSecondaryBrush", "AccentTextFillColorTertiaryBrush" })
                Set(key, strong);
            Set("AccentFillColorSecondaryBrush", Color.FromArgb(0xE6, strong.R, strong.G, strong.B));
            Set("AccentFillColorTertiaryBrush", Color.FromArgb(0xCC, strong.R, strong.G, strong.B));
            Set("TextOnAccentFillColorPrimaryBrush", light ? Colors.White : Color.FromRgb(0x06, 0x1E, 0x1B));
            // The Fluent theme reads the system accent keys directly.
            Color Mix(Color c, Color to, double t) => Color.FromRgb((byte)(c.R + (to.R - c.R) * t), (byte)(c.G + (to.G - c.G) * t), (byte)(c.B + (to.B - c.B) * t));
            var teal = Color.FromRgb(0x2E, 0x96, 0x8C);
            Resources[SystemColors.AccentColorKey] = teal;
            Resources[SystemColors.AccentColorBrushKey] = new SolidColorBrush(teal);
            (object key, Color c)[] shades =
            [
                (SystemColors.AccentColorLight1Key, Mix(teal, Colors.White, 0.2)), (SystemColors.AccentColorLight2Key, Mix(teal, Colors.White, 0.4)),
                (SystemColors.AccentColorLight3Key, Mix(teal, Colors.White, 0.6)), (SystemColors.AccentColorDark1Key, Mix(teal, Colors.Black, 0.2)),
                (SystemColors.AccentColorDark2Key, Mix(teal, Colors.Black, 0.4)), (SystemColors.AccentColorDark3Key, Mix(teal, Colors.Black, 0.6)),
            ];
            foreach (var (key, c) in shades) Resources[key] = c;
            Resources[SystemColors.AccentColorLight1BrushKey] = new SolidColorBrush(Mix(teal, Colors.White, 0.2));
            Resources[SystemColors.AccentColorLight2BrushKey] = new SolidColorBrush(Mix(teal, Colors.White, 0.4));
            Resources[SystemColors.AccentColorLight3BrushKey] = new SolidColorBrush(Mix(teal, Colors.White, 0.6));
            Resources[SystemColors.AccentColorDark1BrushKey] = new SolidColorBrush(Mix(teal, Colors.Black, 0.2));
            Resources[SystemColors.AccentColorDark2BrushKey] = new SolidColorBrush(Mix(teal, Colors.Black, 0.4));
            Resources[SystemColors.AccentColorDark3BrushKey] = new SolidColorBrush(Mix(teal, Colors.Black, 0.6));
        }
        Resources["OnAccent"] = new SolidColorBrush(hc ? SystemColors.HighlightTextColor : light ? Colors.White : Color.FromRgb(0x06, 0x1E, 0x1B));
    }

    private void Set(string key, Color c) => Resources[key] = new SolidColorBrush(c);

    public static bool IsLight => IsLightTheme();
    /// <summary>True when other programs were shut out of Sesame's memory at start.</summary>
    public static bool Guarded { get; private set; }

    private static bool IsLightTheme() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is int v && v != 0;
}

/// <summary>Turkish when Windows is Turkish, English otherwise.</summary>
internal static class Loc
{
    public static readonly bool Tr = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr";
    public static string T(string en, string tr) => Tr ? tr : en;
}
