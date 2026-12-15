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

        // Chrome starts us as its native-messaging host: no window, just relay.
        if (e.Args.Length > 0 && e.Args[0].StartsWith("chrome-extension://", StringComparison.Ordinal))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            NativeHost.Run(e.Args[0]);
            Shutdown();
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
        Resources["OnAccent"] = new SolidColorBrush(hc ? SystemColors.HighlightTextColor : light ? Colors.White : Color.FromRgb(0x06, 0x1E, 0x1B));
    }

    private void Set(string key, Color c) => Resources[key] = new SolidColorBrush(c);

    private static bool IsLightTheme() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is int v && v != 0;
}

/// <summary>Turkish when Windows is Turkish, English otherwise.</summary>
internal static class Loc
{
    public static readonly bool Tr = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr";
    public static string T(string en, string tr) => Tr ? tr : en;
}
