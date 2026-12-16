using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Sesame.Core.Vault;

namespace Sesame;

/// <summary>
/// Design review without touching the user's screen: renders each page of a throwaway vault to PNGs
/// from a window parked far off-screen that never takes focus. Only with SESAME_DIR set.
/// </summary>
internal static class Qa
{
    private const string Password = "qa password for screenshots";

    public static async Task RunAsync(string outDir, bool light)
    {
        Directory.CreateDirectory(outDir);
        var w = new MainWindow(qa: true)
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000,
            ShowActivated = false, ShowInTaskbar = false,
        };
        w.Show();
        await Settle(800);
        await Settle();
        Shot(w, Path.Combine(outDir, "1-lock.png"));
        w.QaExplain(0, 1); await Settle(1200); Shot(w, Path.Combine(outDir, "1b-how.png"));
        w.QaExplain(2, 3); await Settle(1200); Shot(w, Path.Combine(outDir, "1c-risk.png"));
        w.QaExplain(0, 3); await Task.Delay(250); Shot(w, Path.Combine(outDir, "1e-anim-a.png"));
        await Task.Delay(900); Shot(w, Path.Combine(outDir, "1e-anim-b.png"));
        await Task.Delay(900); Shot(w, Path.Combine(outDir, "1e-anim-c.png"));
        w.QaExplain(1, 0); await Task.Delay(1500); Shot(w, Path.Combine(outDir, "1f-orbit.png"));
        w.QaExplain(-1, 0); await Settle(300);

        var vault = w.QaOpenOrCreate(Password, Seed);
        await Settle();
        w.QaSelectFirst();
        await Settle();
        Shot(w, Path.Combine(outDir, "2-vault.png"));
        double h = w.Height; w.Height = 1000;
        await Settle();
        Shot(w, Path.Combine(outDir, "2c-tall.png"));
        w.Height = h;
        w.QaSelect("Maaş kartı");
        await Settle();
        Shot(w, Path.Combine(outDir, "2d-card.png"));
        w.QaSelect("Ev Wi-Fi");
        await Settle();
        Shot(w, Path.Combine(outDir, "2e-wifi.png"));
        w.QaNew(EntryKind.Identity);
        await Settle();
        Shot(w, Path.Combine(outDir, "2f-new-id.png"));
        w.QaCancelEdit();
        w.QaSelectFirst();
        await Settle();
        w.QaEdit();
        await Settle();
        Shot(w, Path.Combine(outDir, "2b-edit.png"));
        w.QaCancelEdit();
        await Settle();
        foreach (var (page, n) in new[] { ("health", 3), ("gen", 4), ("security", 5), ("fav", 6), ("trash", 9) })
        {
            w.QaPage(page);
            await Settle(page == "security" ? 1600 : 1300);
            Shot(w, Path.Combine(outDir, $"{n}-{page}.png"));
            if (page == "security")
            {
                await w.QaMakeRecovery();
                await Settle(900);
                Shot(w, Path.Combine(outDir, "5b-recovery.png"));
                w.QaRecoveryDone();
            }
        }
        w.Width = 900; w.QaPage("vault");
        await Settle();
        Shot(w, Path.Combine(outDir, "7-narrow.png"));
        w.Width = 1180; w.LockNow();
        await Settle();
        Shot(w, Path.Combine(outDir, "8-locked.png"));
        w.QaForgot();
        await Settle();
        Shot(w, Path.Combine(outDir, "8b-recover.png"));
        bool ok = await w.QaRecover("Yeni-Ana-Parola-2026");
        File.WriteAllText(Path.Combine(outDir, "recover-result.txt"), ok ? "unlocked" : "FAILED");
        w.Quit();
    }

    private static void Seed(Vault v)
    {
        string[][] rows =
        [
            ["Gmail", "https://mail.google.com", "ornek@gmail.com", "Kuzey-Ruzgari-47!"],
            ["Ziraat Bankası", "https://www.ziraatbank.com.tr", "12345678901", "123456"],
            ["GitHub", "https://github.com", "ornek-dev", "Same-Strong-Pass-99"],
            ["Netflix", "https://www.netflix.com", "ornek@gmail.com", "Same-Strong-Pass-99"],
            ["Trendyol", "https://www.trendyol.com", "ornek@gmail.com", "x7#Lq9!vR2@pW5"],
            ["e-Devlet", "https://www.turkiye.gov.tr", "12345678901", "Mavi.Deniz.Kum.Tas.2024"],
            ["Spotify", "https://open.spotify.com", "ornek", "spotify1"],
            ["Amazon", "https://www.amazon.com.tr", "ornek@gmail.com", "Hn4!kP8@zQ1#mW6"],
        ];
        foreach (var r in rows)
        {
            var e = new Entry { Title = r[0], Url = r[1], Username = r[2], Favorite = r[0] is "Gmail" or "e-Devlet", Critical = r[0] is "Ziraat Bankası" };
            if (r[0] == "Amazon") e.PasswordChanged = DateTimeOffset.UtcNow.AddYears(-2);
            v.Add(e, r[3]);
        }
        var gmail = v.Entries.First(e => e.Title == "Gmail");
        v.Update(gmail, "Eski-Parola-2023!"); v.Update(gmail, "Kuzey-Ruzgari-47!");
        foreach (var t in v.Entries.Where(e => e.Title is "Gmail" or "Amazon" or "GitHub")) v.SetTotp(t, "JBSWY3DPEHPK3PXP");
        var card = v.Add(new Entry { Kind = EntryKind.Card, Title = "Maaş kartı", Username = "AD SOYAD", Extra = "08/29" }, "4111 1111 1111 1111");
        v.SetPin(card, "123");
        v.Add(new Entry { Kind = EntryKind.Wifi, Title = "Ev Wi-Fi" }, "Deniz-Feneri-2026");
        v.Add(new Entry { Kind = EntryKind.Note, Title = "Kurulum notları" }, "", "Modem arayüzü 192.168.1.1\nYönetici parolası kasada.");
        v.Add(new Entry { Title = "Eski forum", Url = "https://forum.example.org", Username = "ornek" }, "x");
        v.Remove(v.Entries.First(e => e.Title == "Eski forum"));
        v.Save();
    }

    private static async Task Settle(int ms = 1300)
    {
        await Application.Current.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        await Task.Delay(ms);
    }

    private static void Shot(Window w, string file)
    {
        var root = (FrameworkElement)w.Content;
        var dpi = VisualTreeHelper.GetDpi(root);
        var bmp = new RenderTargetBitmap((int)(root.ActualWidth * dpi.DpiScaleX), (int)(root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            // Mica isn't part of the visual tree; paint the base colour behind it like the real window shows.
            dc.DrawRectangle((Brush)Application.Current.FindResource("SolidBackgroundFillColorBaseBrush"), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
        }
        bmp.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(file);
        enc.Save(fs);
    }
}
