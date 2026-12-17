using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Sesame.Bridge;
using Sesame.Controls;
using Sesame.Core.Bridge;
using Sesame.Core.Crypto;
using Sesame.Core.Tools;
using Sesame.Core.Vault;
using Microsoft.Win32;

namespace Sesame;

public partial class MainWindow : Window, IBridgeHost
{
    // SESAME_DIR lets tests run against a throwaway vault.
    private static readonly string Dir = Environment.GetEnvironmentVariable("SESAME_DIR") is { Length: > 0 } d ? d
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Sesame");
    private static readonly string VaultPath = Path.Combine(Dir, "vault.sesame");
    private static readonly string KeyPath = Path.Combine(Dir, "vault.skey");
    private static readonly string RecoveryPath = Path.Combine(Dir, "vault.recovery");
    private bool _recovering;
    private static readonly string ExtensionDir = Path.Combine(Dir, "chrome-extension");
    private static readonly TimeSpan IdleLock = TimeSpan.FromMinutes(2);
    /// <summary>Away from Sesame (another window in front) this long, and the vault locks.</summary>
    private static readonly TimeSpan AwayLock = TimeSpan.FromSeconds(60);

    private Vault? _vault;
    private Entry? _current;
    private HealthReport? _health;
    private bool _isNew, _pwdDirty, _syncingPwd, _helloSupported;
    private Settings _settings = Settings.Load(Dir);
    private PipeServer? _pipe;
    private readonly DispatcherTimer _idle = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(2.5) };

    private bool FirstRun => !File.Exists(VaultPath);
    private bool HelloEnabled => File.Exists(Hello.FileIn(Dir));
    private bool HelloAllowedNow => HelloEnabled && _helloSupported && DateTimeOffset.UtcNow - _settings.LastPasswordUnlock < Hello.PasswordEvery;
    private IntPtr Hwnd => new WindowInteropHelper(this).Handle;

    private readonly bool _qa;

    public MainWindow() : this(qa: false) { }

    internal MainWindow(bool qa)
    {
        _qa = qa;
        InitializeComponent();
        ApplyText();

        _idle.Tick += (_, _) => { if (_vault is not null && Idle() > IdleLock) Lock(); };
        _idle.Start();
        _toastTimer.Tick += (_, _) => { Toast.Visibility = Visibility.Collapsed; _toastAction = null; _toastTimer.Stop(); };
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerMode;

        // Hidden from screenshots and recordings; QA runs against a throwaway vault may opt out to check the design.
        bool allowCapture = Environment.GetEnvironmentVariable("SESAME_QA_CAPTURE") == "1" && Environment.GetEnvironmentVariable("SESAME_DIR") is not null;
        SourceInitialized += (_, _) =>
        {
            if (!allowCapture) SetWindowDisplayAffinity(Hwnd, WdaExcludeFromCapture);
            if (_qa) return;
            RegisterHotKey(Hwnd, HotKeyId, ModControl | ModAlt | ModNoRepeat, (uint)KeyInterop.VirtualKeyFromKey(Key.P));
            HwndSource.FromHwnd(Hwnd).AddHook(WndProc);
        };
        // Lock-screen motion stops whenever nobody can see it (tray, minimised).
        IsVisibleChanged += (_, _) => Ambient();
        StateChanged += (_, _) => Ambient();
        Loaded += async (_, _) =>
        {
            _helloSupported = await Hello.IsSupportedAsync();
            ShowLock();
            if (HelloAllowedNow && !_qa) OnHelloUnlock(this, new RoutedEventArgs());
        };

        if (qa) return; // design screenshots: no tray, no browser bridge, no hotkey, no auto Hello
        try { Pipe.Register(Dir); ExtensionFiles.Extract(ExtensionDir); } catch { /* the app works without the browser bridge */ }
        var bridge = new BridgeService(this);
        _pipe = new PipeServer(req => Dispatcher.InvokeAsync(() => bridge.HandleAsync(req)).Task.Unwrap(), TrustOriginAsync);
        _pipe.Start();
        _tray = new Tray(this);
        _usb.Tick += (_, _) => UsbTick();
        _usb.Start();
        _away.Tick += (_, _) => { _away.Stop(); if (_vault is not null && !IsActive) { Lock(); } };
        Activated += (_, _) => OnBack();
        Deactivated += (_, _) => Dispatcher.BeginInvoke(OnAway, DispatcherPriority.Background);
        new WindowInteropHelper(this).EnsureHandle(); // hotkey works even when started hidden in the tray
    }

    private Tray? _tray;
    private readonly DispatcherTimer _away = new() { Interval = AwayLock };
    private bool _helloBusy;

    /// <summary>Another window came to the front: cover the vault at once, lock it if you stay away.</summary>
    private void OnAway()
    {
        if (_vault is null || IsActive) return;
        // Sesame's own dialogs and menus don't count as leaving.
        if (Application.Current.Windows.OfType<Window>().Any(w => w != this && w.IsActive)) return;
        VaultView.Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 28 };
        CurtainTitle.Text = Loc.T("Sesame is hidden", "Sesame gizlendi");
        CurtainText.Text = Loc.T("Click to show. It locks after a minute away.", "Göstermek için tıkla. Bir dakika uzak kalırsan kilitlenir.");
        Curtain.Visibility = Visibility.Visible;
        _away.Stop(); _away.Start();
    }

    /// <summary>Back to Sesame: lift the curtain, or offer Windows Hello straight away if it locked meanwhile.</summary>
    private void OnBack()
    {
        _away.Stop();
        VaultView.Effect = null;
        Curtain.Visibility = Visibility.Collapsed;
        // Coming back to a locked Sesame never pops Windows Hello by itself; the button waits, one key away.
        if (_vault is null && !FirstRun && HelloAllowedNow && !_helloBusy && LockView.IsVisible && HelloButton.IsVisible)
            HelloButton.Focus();
    }
    private bool _quitting, _toldTray;

    public bool IsUnlocked => _vault is not null;
    public int EntryCount => _vault?.Entries.Count ?? 0;
    public void LockNow() => Lock();

    public void CopyNewPassword()
    {
        if (SecureClipboard.CopySecret(PasswordGenerator.Generate())) _tray?.Notify(Loc.T("New password copied — clears in 20 s", "Yeni parola kopyalandı — 20 sn sonra silinir"));
    }

    internal async Task QaMakeRecovery()
    {
        OnRecMake(this, new RoutedEventArgs());
        while (!RecMake.IsEnabled || RecShow.Visibility != Visibility.Visible) await Task.Delay(100);
        _qaCode = RecCodeText.Text;
    }
    private string _qaCode = "";
    internal void QaRecoveryDone() => OnRecDone(this, new RoutedEventArgs());
    internal void QaExplain(int topic, int step)
    {
        if (Explainer.Current?.Parent is Panel p) p.Children.Remove(Explainer.Current);
        if (topic < 0) return;
        var (t, st) = topic switch { 0 => (Explainers.HowTitle, Explainers.How), 1 => (Explainers.TrustTitle, Explainers.Trust), 2 => (Explainers.RiskTitle, Explainers.Risks), _ => (Explainers.ExtTitle, Explainers.Extension) };
        Explainer.Show(Root, t, st);
        Dispatcher.BeginInvoke(() => Explainer.Current?.GoTo(step), System.Windows.Threading.DispatcherPriority.Loaded);
    }
    internal void QaForgot() => OnForgot(this, new RoutedEventArgs());
    internal async Task<bool> QaRecover(string newPwd)
    {
        RecoverCode.Text = _qaCode.ToLowerInvariant().Replace("-", " ");
        Master.Password = Confirm.Password = newPwd;
        await Recover();
        return _vault is not null && Vault.Open(VaultPath, newPwd, KeyFile.Read(KeyPath)) is { } v && v.Entries.Count > 0;
    }

    internal Vault QaOpenOrCreate(string password, Action<Vault> seed)
    {
        Vault v;
        if (FirstRun)
        {
            Directory.CreateDirectory(Dir);
            var key = KeyFile.Generate();
            KeyFile.Write(KeyPath, key);
            // Lightest allowed cost: QA renders must not load the machine (real vaults keep the 1 GiB default).
            v = Vault.Create(VaultPath, password, key, new KdfParams(19 * 1024, 2, 1));
            seed(v);
        }
        else v = Vault.Open(VaultPath, password, KeyFile.Read(KeyPath));
        Opened(v);
        return v;
    }

    internal void QaSelectFirst() { if (List.Items.Count > 0) List.SelectedIndex = 1; }
    internal void QaSelect(string title)
    {
        foreach (var it in List.Items) if (it is Row r && r.Entry.Title == title) { List.SelectedItem = it; return; }
    }
    internal void QaNew(EntryKind k) => NewOf(k);
    internal void QaPage(string key) => ShowPage(key);
    internal void QaEdit() => OnEdit(this, new RoutedEventArgs());
    internal void QaCancelEdit() => OnCancelEdit(this, new RoutedEventArgs());

    public void Quit()
    {
        _quitting = true;
        Close();
        Application.Current.Shutdown();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // The close button hides to the tray, so the Chrome extension and Ctrl+Alt+P keep working.
        if (!_quitting)
        {
            e.Cancel = true;
            Hide();
            if (!_toldTray) { _toldTray = true; _tray?.Notify(Loc.T("Still running here. Right-click to quit.", "Burada çalışmaya devam ediyor. Çıkmak için sağ tıkla.")); }
            return;
        }
        _tray?.Dispose();
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerMode;
        UnregisterHotKey(Hwnd, HotKeyId);
        _pipe?.Dispose();
        Lock();
        SecureClipboard.ClearNow();
        base.OnClosing(e);
    }

    // ── Text ───────────────────────────────────────────────────────────────

    private void ApplyText()
    {
        SearchHint.Text = Loc.T("Search sites and usernames", "Site veya kullanıcı adı ara");
        ImportLabel.Text = Loc.T("Import", "İçe aktar");
        BackupLabel.Text = Loc.T("Back up", "Yedekle");
        LockLabel.Text = Loc.T("Lock", "Kilitle");
        NewLabel.Text = Loc.T("New", "Yeni");
        HelloLabel.Text = Loc.T("Unlock with Windows Hello", "Windows Hello ile aç");
        LTitle.Text = Loc.T("Name", "Ad");
        LUrl.Text = Loc.T("Website", "Web sitesi");
        LUser.Text = Loc.T("Username or email", "Kullanıcı adı veya e-posta");
        LPwd.Text = Loc.T("Password", "Parola");
        LNotes.Text = Loc.T("Notes", "Notlar");
        LTotp.Text = Loc.T("2FA code", "2FA kodu");
        TotpHint.Text = Loc.T("Paste the setup key or otpauth:// link from the site's 2FA page. Leave empty for none.",
                              "Sitenin 2FA sayfasındaki kurulum anahtarını ya da otpauth:// bağlantısını yapıştır. Yoksa boş bırak.");
        Tip(CopyTotp, "Copy 2FA code", "2FA kodunu kopyala");
        FFav.Content = Loc.T("Favourite", "Sık kullanılan");
        FCritical.Content = Loc.T("Ask for Windows Hello", "Windows Hello sor");
        SaveButton.Content = Loc.T("Save", "Kaydet");
        CancelEdit.Content = Loc.T("Cancel", "Vazgeç");
        EditKeysHint.Text = "Ctrl+S · Esc";
        DeleteLabel.Text = Loc.T("Delete this login", "Bu kaydı sil");
        BigCopyPwdLabel.Text = Loc.T("Copy password", "Parolayı kopyala");
        BigCopyUserLabel.Text = Loc.T("Copy username", "Kullanıcı adını kopyala");
        OpenSiteLabel.Text = Loc.T("Open website", "Siteyi aç");
        EditLabel.Text = Loc.T("Edit", "Düzenle");
        NoSelectionTitle.Text = Loc.T("Pick a login", "Bir kayıt seç");
        NoSelectionText.Text = Loc.T("Or add a new one. Everything stays on this PC.", "Ya da yeni bir tane ekle. Hepsi bu bilgisayarda kalır.");
        ShortcutBadges.Children.Clear();
        foreach (var (keys, en, tr) in new[] { ("Ctrl+F", "Search", "Ara"), ("Ctrl+N", "New login", "Yeni kayıt"), ("Ctrl+Alt+P", "Open from anywhere", "Her yerden aç") })
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8), Width = 240 };
            var badge = new Border { Style = (Style)FindResource("Badge"), MinWidth = 92, Padding = new Thickness(8, 3, 8, 3) };
            badge.Child = new TextBlock { Text = keys, FontSize = 12, FontFamily = new FontFamily("Cascadia Mono, Consolas"), HorizontalAlignment = HorizontalAlignment.Center };
            DockPanel.SetDock(badge, Dock.Left);
            row.Children.Add(badge);
            var t = new TextBlock { Text = Loc.T(en, tr), FontSize = 13, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            row.Children.Add(t);
            ShortcutBadges.Children.Add(row);
        }
        ProtectedText.Text = Loc.T("Protected with Windows Hello", "Windows Hello ile korumalı");
        System.Windows.Automation.AutomationProperties.SetName(ToastClose, Loc.T("Close message", "Mesajı kapat"));
        MenuCopyPwd.Header = Loc.T("Copy password", "Parolayı kopyala");
        MenuCopyUser.Header = Loc.T("Copy username", "Kullanıcı adını kopyala");
        MenuOpen.Header = Loc.T("Open website", "Siteyi aç");
        MenuDelete.Header = Loc.T("Delete", "Sil");
        GenHeader.Text = Loc.T("Generator", "Parola üretici");
        GenSummary.Text = Loc.T("A fresh, strong password whenever you need one.", "Gerektiğinde güçlü, yeni bir parola.");
        GenCopyLabel.Text = Loc.T("Copy", "Kopyala");
        GenNewLabel.Text = Loc.T("New", "Yenile");
        GenLengthLabel.Text = Loc.T("Length", "Uzunluk");
        GenModeChars.Content = Loc.T("Characters", "Karakter");
        GenModeWords.Content = Loc.T("Words", "Kelime");
        GenSymbols.Content = Loc.T("Include symbols (!@#…)", "Simge ekle (!@#…)");
        HealthKicker.Text = Loc.T("Password health", "Parola sağlığı");
        HealthEmptyText.Text = Loc.T("All passwords look good.", "Bütün parolalar iyi görünüyor.");
        VaultHeader.Text = Loc.T("Vault", "Kasa");
        RailLabel.Text = Loc.T("Password health", "Parola sağlığı");

        SecHeading.Text = Loc.T("Security", "Güvenlik");
        SecIntro.Text = Loc.T("Sesame never goes online. These settings keep your passwords safe.",
                              "Sesame hiç internete çıkmaz. Bu ayarlar parolalarını korur.");
        SecHelloTitle.Text = "Windows Hello";
        SecExtTitle.Text = Loc.T("Chrome extension", "Chrome eklentisi");
        SecRecTitle.Text = Loc.T("Recovery code", "Kurtarma kodu");
        KnowGoodTitle.Text = Loc.T("What Sesame protects", "Sesame neyi korur");
        HowLink.Content = SecHowBtn.Content = Loc.T("How it works", "Nasıl çalışır");
        SecTrustBtn.Content = Loc.T("Why trust it", "Neden güvenilir");
        RiskLink.Content = SecRiskBtn.Content = Loc.T("Risks and responsibility", "Riskler ve sorumluluk");
        ExtHowLink.Content = Loc.T("How does it work?", "Nasıl çalışır?");
        AcceptText.Text = Loc.T("I understand Sesame comes without warranty and that only I can recover my vault.",
                                "Sesame'in garantisiz sunulduğunu ve kasamı yalnız benim kurtarabileceğimi anlıyorum.");
        KnowRiskTitle.Text = Loc.T("Good to know", "Bilmen gereken");
        KnowGood.Children.Clear();
        foreach (var (en, tr) in new[]
        {
            ("A stolen vault file can't be opened.", "Çalınan kasa dosyası açılamaz."),
            ("Nothing is ever sent online.", "Hiçbir şey internete gönderilmez."),
            ("Other apps can't read Sesame's memory.", "Diğer uygulamalar Sesame'in belleğini okuyamaz."),
            ("Hidden from screenshots and screen sharing.", "Ekran görüntüsünde ve paylaşımda görünmez."),
            ("Locks itself when you step away.", "Başından kalkınca kendini kilitler."),
        })
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            var tick = new TextBlock { Text = "\uE73E", FontSize = 12, Width = 22, VerticalAlignment = VerticalAlignment.Center };
            tick.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            tick.SetResourceReference(TextBlock.ForegroundProperty, "Success");
            row.Children.Add(tick);
            row.Children.Add(new TextBlock { Text = Loc.T(en, tr), FontSize = 13, TextWrapping = TextWrapping.Wrap });
            KnowGood.Children.Add(row);
        }
        KnowRisk.Text = Loc.T(
            "No password app can stop a virus that is already running on your PC with admin rights: it can see what you type and what is on screen. " +
            "Keep Windows up to date, use a standard account for daily work, and open Sesame with Windows Hello so your master password is never typed.",
            "Hiçbir parola uygulaması, bilgisayarında zaten yönetici yetkisiyle çalışan bir virüsü durduramaz: yazdığını ve ekrandakini görebilir. " +
            "Windows'u güncel tut, günlük işler için standart hesap kullan ve Sesame'i Windows Hello ile aç; böylece ana parolan hiç yazılmaz.");
        SecUsbTitle.Text = Loc.T("Automatic USB backup", "USB'ye otomatik yedek");
        UsbOff.Content = Loc.T("Turn off", "Kapat");
        RecPrint.Content = Loc.T("Print", "Yazdır");
        RecDone.Content = Loc.T("I saved it", "Sakladım");
        RecShowHint.Text = Loc.T("Write it down or print it. Keep it away from this PC. It's shown only once.",
                                 "Yaz ya da yazdır. Bu bilgisayardan uzakta sakla. Yalnız bir kez gösterilir.");
        CodeLabel.Text = Loc.T("Recovery code", "Kurtarma kodu");
        ForgotLink.Content = Loc.T("Forgot your password?", "Parolanı mı unuttun?");
        SecPwdTitle.Text = Loc.T("Change master password", "Ana parolayı değiştir");
        LCur.Text = Loc.T("Current password", "Şu anki parola");
        LNew1.Text = Loc.T("New password", "Yeni parola");
        LNew2.Text = Loc.T("Type it again", "Tekrar yaz");
        ChangePwd.Content = Loc.T("Change password", "Parolayı değiştir");
        SecPcTitle.Text = Loc.T("This PC", "Bu bilgisayar");
        FamilyHeader.Text = Loc.T("Also by Malthen", "Malthen'den");
        KestrelText.Text = Loc.T("Keeps your PC clean and fast", "Bilgisayarını temiz ve hızlı tutar");
        ExtFolder.Content = Loc.T("Open folder", "Klasörü aç");
        ExtUnpair.Content = Loc.T("Disconnect", "Bağlantıyı kes");

        Tip(CopyUser, "Copy username", "Kullanıcı adını kopyala");
        Tip(CopyPwd, "Copy password", "Parolayı kopyala");
        Tip(ShowPwd, "Show", "Göster");
        Tip(GenPwd, "New password", "Yeni parola");
    }

    private static void Tip(Button b, string en, string tr)
    {
        ToolTipService.SetToolTip(b, Loc.T(en, tr));
        System.Windows.Automation.AutomationProperties.SetName(b, en);
    }

    // ── Lock screen ────────────────────────────────────────────────────────

    private void ShowLock()
    {
        bool first = FirstRun;
        if (_recovering && !first) { ShowRecover(); return; }
        RecoverRow.Visibility = Visibility.Collapsed;
        ForgotLink.Visibility = !first && File.Exists(RecoveryPath) ? Visibility.Visible : Visibility.Collapsed;
        ForgotLink.Content = Loc.T("Forgot your password?", "Parolanı mı unuttun?");
        LockTitle.Text = first ? Loc.T("Create your vault", "Kasanı oluştur") : Loc.T("Sesame is locked", "Sesame kilitli");
        LockHint.Text = first
            ? Loc.T("Pick a long master password. A few random words work well.\nIf you forget it, only a recovery code gets you back in.",
                    "Uzun bir ana parola seç. Birkaç rastgele kelime iyi olur.\nUnutursan yalnız kurtarma kodu açar.")
            : HelloEnabled && !HelloAllowedNow && _helloSupported
                ? Loc.T("Weekly check: type your master password.", "Haftalık kontrol: ana parolanı yaz.")
                : Loc.T("Enter your master password.", "Ana parolanı yaz.");
        PwdLabel.Text = Loc.T("Master password", "Ana parola");
        ConfirmLabel.Text = Loc.T("Type it again", "Tekrar yaz");
        ConfirmRow.Visibility = first ? Visibility.Visible : Visibility.Collapsed;
        AcceptTerms.Visibility = first ? Visibility.Visible : Visibility.Collapsed;
        HelloButton.Visibility = !first && HelloAllowedNow ? Visibility.Visible : Visibility.Collapsed;
        UnlockButton.Content = first ? Loc.T("Create vault", "Kasayı oluştur") : Loc.T("Unlock", "Kilidi aç");
        // With Windows Hello on, it is the main way in; the password stays one click away.
        bool helloFirst = !first && HelloAllowedNow;
        UnlockButton.Style = (Style)FindResource(helloFirst ? typeof(Button) : "PrimaryButton");
        HelloButton.Style = (Style)FindResource(helloFirst ? "PrimaryButton" : typeof(Button));
        FillTrustRows();
        LockError.Visibility = Visibility.Collapsed;
        Working.Visibility = Visibility.Collapsed;
        UnlockButton.IsEnabled = HelloButton.IsEnabled = true;
        LockView.Visibility = Visibility.Visible;
        TextureHost.Visibility = Visibility.Collapsed; // the lock dial stands alone
        VaultView.Visibility = SearchHost.Visibility = TitleActions.Visibility = Visibility.Collapsed;
        Motion.Reset(LockCard, LockGlow);
        Motion.FadeUp(LockCard, 60, 18, 480);
        LockDial.BeginAnimation(OpacityProperty, null); LockDial.Opacity = 0.16;
        Ambient();
        Master.Focus();
    }

    private void ShowRecover()
    {
        LockTitle.Text = Loc.T("Recover your vault", "Kasanı kurtar");
        LockHint.Text = Loc.T("Type your recovery code, then pick a new master password.",
                              "Kurtarma kodunu yaz, sonra yeni bir ana parola seç.");
        PwdLabel.Text = Loc.T("New master password", "Yeni ana parola");
        ConfirmLabel.Text = Loc.T("Type it again", "Tekrar yaz");
        RecoverRow.Visibility = ConfirmRow.Visibility = Visibility.Visible;
        HelloButton.Visibility = Visibility.Collapsed;
        UnlockButton.Content = Loc.T("Set new password", "Yeni parolayı kaydet");
        UnlockButton.Style = (Style)FindResource("PrimaryButton");
        ForgotLink.Content = Loc.T("Back", "Geri");
        ForgotLink.Visibility = Visibility.Visible;
        LockError.Visibility = Working.Visibility = Visibility.Collapsed;
        UnlockButton.IsEnabled = true;
        RecoverCode.Focus();
    }

    private void OnForgot(object sender, RoutedEventArgs e)
    {
        _recovering = !_recovering;
        Master.Clear(); Confirm.Clear(); RecoverCode.Clear();
        ShowLock();
    }

    private async Task Recover()
    {
        string code = Recovery.Normalize(RecoverCode.Text), pwd = Master.Password;
        if (code.Length != 24) { Fail(Loc.T("The code has 24 letters and digits.", "Kod 24 harf ve rakamdan oluşur.")); return; }
        if (pwd != Confirm.Password) { Fail(Loc.T("The two passwords don't match.", "İki parola aynı değil.")); return; }
        if (pwd.Length < 12) { Fail(Loc.T("At least 12 characters.", "En az 12 karakter.")); return; }
        Busy(Loc.T("Recovering…", "Kurtarılıyor…"));
        try
        {
            var v = await Task.Run(() =>
            {
                var vault = Recovery.Open(VaultPath, File.ReadAllBytes(RecoveryPath), code);
                byte[] key = KeyFile.Generate();
                vault.ChangeCredentials(pwd, key);
                KeyFile.Write(KeyPath, key);
                return vault;
            });
            RecoverCode.Clear(); Master.Clear(); Confirm.Clear();
            _recovering = false;
            _settings.LastPasswordUnlock = DateTimeOffset.UtcNow;
            _settings.Save(Dir);
            Opened(v);
            ShowToast(Loc.T("New password set. Back up again: your key file changed.",
                            "Yeni parola kaydedildi. Yeniden yedekle: anahtar dosyan değişti."), 8);
        }
        catch (WrongCredentialsException) { Fail(Loc.T("That code isn't right. Check it and try again.", "Kod doğru değil. Kontrol edip tekrar dene.")); Motion.Shake(LockCard); }
        catch (Exception ex) { Fail(ex.Message); }
        finally { NotBusy(); }
    }

    // ── Recovery code (Security page) ──────────────────────────────────────

    private void FillRecovery()
    {
        bool has = File.Exists(RecoveryPath);
        SecRecText.Text = has
            ? Loc.T($"Ready, made {File.GetLastWriteTime(RecoveryPath):d}. Opens Sesame if you forget your password.",
                    $"Hazır, {File.GetLastWriteTime(RecoveryPath):d} tarihli. Parolanı unutursan Sesame'i açar.")
            : Loc.T("Forgot your password? A printed code gets you back in.", "Parolanı unutursan basılı bir kod seni geri sokar.");
        RecMake.Content = has ? Loc.T("Make a new code", "Yeni kod oluştur") : Loc.T("Create code", "Kod oluştur");
        RecMake.Style = (Style)FindResource(has ? typeof(Button) : "PrimaryButton");
    }

    private async void OnRecMake(object sender, RoutedEventArgs e)
    {
        if (_vault is null) return;
        if (File.Exists(RecoveryPath) && Dialog.Show(this,
                Loc.T("Make a new recovery code?\n\nYour old code stops working.", "Yeni kurtarma kodu oluşturulsun mu?\n\nEski kodun artık çalışmaz."),
                "Sesame", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No,
                yes: Loc.T("Make new code", "Yeni kod oluştur"), no: Loc.T("Cancel", "Vazgeç")) != MessageBoxResult.Yes) return;
        RecMake.IsEnabled = false;
        var vault = _vault;
        try
        {
            string code = Recovery.NewCode();
            byte[] blob = await Task.Run(() => Recovery.Seal(vault, code));
            string tmp = RecoveryPath + ".tmp";
            File.WriteAllBytes(tmp, blob);
            File.Move(tmp, RecoveryPath, overwrite: true);
            RecCodeText.Text = code;
            RecShow.Visibility = Visibility.Visible;
            FillSecurity();
            UpdateLayout();
            RecShow.BringIntoView();
            Motion.FadeUp(RecShow, 0, 8, 300);
        }
        catch (Exception ex) { ShowToast(ex.Message, 5, problem: true); }
        finally { RecMake.IsEnabled = true; }
    }

    private void OnRecDone(object sender, RoutedEventArgs e)
    {
        RecCodeText.Text = "";
        RecShow.Visibility = Visibility.Collapsed;
        FillSecurity();
    }

    private void OnRecPrint(object sender, RoutedEventArgs e)
    {
        var pd = new PrintDialog();
        if (pd.ShowDialog() != true) return;
        var doc = new FlowDocument { PagePadding = new Thickness(72), FontFamily = new FontFamily("Segoe UI"), ColumnWidth = double.PositiveInfinity };
        doc.Blocks.Add(new Paragraph(new Run(Loc.T("Sesame recovery code", "Sesame kurtarma kodu"))) { FontSize = 26, FontWeight = FontWeights.SemiBold });
        doc.Blocks.Add(new Paragraph(new Run(RecCodeText.Text)) { FontFamily = new FontFamily("Consolas"), FontSize = 30, Margin = new Thickness(0, 24, 0, 24) });
        doc.Blocks.Add(new Paragraph(new Run(Loc.T(
            $"Made {DateTime.Now:d} on {Environment.MachineName}.\nIf you forget your master password, open Sesame, choose \"Forgot your password?\" and type this code.\nKeep this page somewhere safe, away from the computer. Anyone with it and your PC can open your vault.",
            $"{DateTime.Now:d} tarihinde {Environment.MachineName} üzerinde oluşturuldu.\nAna parolanı unutursan Sesame'i aç, \"Parolanı mı unuttun?\" seç ve bu kodu yaz.\nBu sayfayı bilgisayardan uzakta, güvenli bir yerde sakla. Bu sayfaya ve bilgisayarına erişen kasanı açabilir.")))
            { FontSize = 14 });
        try { pd.PrintDocument(((IDocumentPaginatorSource)doc).DocumentPaginator, "Sesame"); }
        catch (Exception ex) { ShowToast(Loc.T("Couldn't print: ", "Yazdırılamadı: ") + ex.Message, 5, problem: true); }
    }

    // ── Explainers ─────────────────────────────────────────────────────────

    private void OnExplainHow(object sender, RoutedEventArgs e) => Explainer.Show(Root, Explainers.HowTitle, Explainers.How);
    private void OnExplainTrust(object sender, RoutedEventArgs e) => Explainer.Show(Root, Explainers.TrustTitle, Explainers.Trust);
    private void OnExplainRisks(object sender, RoutedEventArgs e) => Explainer.Show(Root, Explainers.RiskTitle, Explainers.Risks);
    private void OnExplainExt(object sender, RoutedEventArgs e) => Explainer.Show(Root, Explainers.ExtTitle, Explainers.Extension);

    // ── Ambient motion (lock screen) ───────────────────────────────────────

    private bool _ambientOn;

    /// <summary>
    /// The lock screen's slow dial and breathing light run only while someone can see them: never hidden in
    /// the tray, minimised, or once the vault is open. Both are cached as bitmaps, so a frame is a GPU
    /// transform of a picture, not a redraw, and they tick at 20-30 fps instead of 60.
    /// </summary>
    private void Ambient()
    {
        bool want = Motion.On && IsVisible && WindowState != WindowState.Minimized && LockView.Visibility == Visibility.Visible;
        if (want == _ambientOn) return;
        _ambientOn = want;
        if (want)
        {
            Motion.Breathe(LockGlow);
            var turn = new System.Windows.Media.Animation.DoubleAnimation(LockDialTurn.Angle, LockDialTurn.Angle + 360, TimeSpan.FromSeconds(240))
                { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever };
            System.Windows.Media.Animation.Timeline.SetDesiredFrameRate(turn, 20);
            LockDialTurn.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, turn);
        }
        else
        {
            double at = LockDialTurn.Angle;
            LockDialTurn.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, null);
            LockDialTurn.Angle = at;
            LockGlow.BeginAnimation(OpacityProperty, null);
        }
    }

    private void FillTrustRows()
    {
        TrustRows.Children.Clear();
        foreach (var (glyph, en, tr) in new[]
        {
            ("\uE80F", "Stays on this PC", "Bu bilgisayarda kalır"),
            ("\uE8CD", "Never goes online", "İnternete hiç çıkmaz"),
            ("\uE72E", "Encrypted with AES-256", "AES-256 ile şifreli"),
        })
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var icon = new TextBlock { Text = glyph, FontSize = 14, Width = 26, VerticalAlignment = VerticalAlignment.Center };
            icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            icon.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            var text = new TextBlock { Text = Loc.T(en, tr), FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
            text.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            row.Children.Add(icon); row.Children.Add(text);
            TrustRows.Children.Add(row);
        }
    }

    private void OnMasterKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) OnUnlock(sender, e); }

    private async void OnUnlock(object sender, RoutedEventArgs e)
    {
        if (_recovering && !FirstRun) { await Recover(); return; }
        string pwd = Master.Password;
        bool first = FirstRun;
        if (pwd.Length == 0) { Fail(Loc.T("Type your master password.", "Ana parolanı yaz.")); return; }
        if (first)
        {
            if (pwd != Confirm.Password) { Fail(Loc.T("The two passwords don't match.", "İki parola aynı değil.")); return; }
            if (pwd.Length < 12) { Fail(Loc.T("At least 12 characters.", "En az 12 karakter.")); return; }
            if (AcceptTerms.IsChecked != true) { Fail(Loc.T("Please read Risks and responsibility, then tick the box.", "Riskler ve sorumluluk bölümünü oku, sonra kutuyu işaretle.")); AcceptTerms.Focus(); return; }
        }

        Busy(first ? Loc.T("Creating your vault…", "Kasan oluşturuluyor…") : Loc.T("Unlocking…", "Kilit açılıyor…"));
        try
        {
            var v = await Task.Run(() =>
            {
                if (first)
                {
                    Directory.CreateDirectory(Dir);
                    var key = KeyFile.Generate();
                    KeyFile.Write(KeyPath, key);
                    return Vault.Create(VaultPath, pwd, key);
                }
                if (!File.Exists(KeyPath)) throw new FileNotFoundException();
                return Vault.Open(VaultPath, pwd, KeyFile.Read(KeyPath));
            });
            Master.Clear(); Confirm.Clear();
            _settings.LastPasswordUnlock = DateTimeOffset.UtcNow;
            _settings.Save(Dir);
            Opened(v);
            if (first)
            {
                ShowToast(Loc.T("Vault ready. Back it up to a USB stick.", "Kasa hazır. Bir USB belleğe yedekle."), 5);
                await Task.Delay(700);
                if (Dialog.Show(this, Loc.T("Create a recovery code?\n\nIf you ever forget your password, a printed code gets you back in.",
                                            "Kurtarma kodu oluşturulsun mu?\n\nParolanı unutursan basılı bir kod seni geri sokar."),
                        "Sesame", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes,
                        yes: Loc.T("Create code", "Kod oluştur"), no: Loc.T("Later", "Sonra")) == MessageBoxResult.Yes)
                { ShowPage("security"); OnRecMake(this, new RoutedEventArgs()); return; }
                // One gentle offer, once: the extension is what makes Sesame effortless day to day.
                await Task.Delay(900);
                if (Dialog.Show(this, Loc.T("Add Sesame to Chrome?\n\nThen logins fill with one click. You can do this later under Security.",
                                            "Sesame Chrome'a eklensin mi?\n\nBöylece girişler tek tıkla dolar. Sonra Güvenlik'ten de ekleyebilirsin."),
                        "Sesame", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes,
                        yes: Loc.T("Add to Chrome", "Chrome'a ekle"), no: Loc.T("Later", "Sonra")) == MessageBoxResult.Yes)
                    GuideExtension();
            }
        }
        catch (WrongCredentialsException) { Fail(Loc.T("That password isn't right. Try again.", "Parola doğru değil. Tekrar dene.")); Master.SelectAll(); Motion.Shake(LockCard); }
        catch (FileNotFoundException) { Fail(Loc.T("Key file missing. Copy vault.skey from your backup to ", "Anahtar dosyası yok. Yedekteki vault.skey'i şuraya kopyala: ") + Dir); }
        catch (Exception ex) { Fail(ex.Message); }
        finally { NotBusy(); }
    }

    private async void OnHelloUnlock(object sender, RoutedEventArgs e)
    {
        if (_helloBusy) return;
        _helloBusy = true;
        Busy(Loc.T("Waiting for Windows Hello…", "Windows Hello bekleniyor…"));
        try
        {
            var v = await Hello.UnlockAsync(VaultPath, Dir);
            if (v is not null) Opened(v);
        }
        catch (WrongCredentialsException)
        {
            await Hello.DisableAsync(Dir);
            Fail(Loc.T("Windows Hello didn't work. Use your password, then turn Hello on again in Security.",
                       "Windows Hello olmadı. Parolanla aç, sonra Güvenlik'ten Hello'yu yeniden aç."));
            ShowLock();
        }
        catch (Exception ex) { Fail(ex.Message); }
        finally { NotBusy(); _helloBusy = false; }
    }

    private void Busy(string text)
    {
        UnlockButton.IsEnabled = HelloButton.IsEnabled = false;
        LockError.Visibility = Visibility.Collapsed;
        Working.Text = text;
        Working.Visibility = Visibility.Visible;
    }

    private void NotBusy() { UnlockButton.IsEnabled = HelloButton.IsEnabled = true; Working.Visibility = Visibility.Collapsed; }

    private void Fail(string text) { LockError.Text = text; LockError.Visibility = Visibility.Visible; }

    private void Lock()
    {
        if (_vault is null) return;
        _editing = false;
        _away.Stop();
        SecureClipboard.ClearNow();
        VaultView.Effect = null;
        Curtain.Visibility = Visibility.Collapsed;
        _vault.Dispose();
        _totp = null; _totpTimer?.Stop(); _tour = false;
        _vault = null;
        TrimMemory();
        _current = null;
        _health = null;
        List.ItemsSource = null;
        ClearDetail();
        Search.Clear();
        CurPwd.Clear(); NewPwd1.Clear(); NewPwd2.Clear();
        ShowLock();
    }

    private void OnLock(object sender, RoutedEventArgs e) { if (ConfirmLeave()) Lock(); }
    private void OnLockCmd(object sender, ExecutedRoutedEventArgs e) { if (ConfirmLeave()) Lock(); }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect)
            Dispatcher.Invoke(Lock);
    }

    private void OnPowerMode(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) Dispatcher.Invoke(Lock);
    }

    // ── Vault ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Unlocking derives the key with Argon2id over 1 GiB of memory; once that is done the memory is garbage.
    /// Collect and compact it straight away so Sesame gives it back to Windows instead of holding it while it sits in the tray.
    /// </summary>
    private void TrimMemory() => Dispatcher.BeginInvoke(() =>
    {
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }, DispatcherPriority.ContextIdle);

    private void Opened(Vault v)
    {
        _vault = v;
        TrimMemory();
        // "Open sesame": the dial spins to the combination, the lock card opens up, then the vault arrives piece by piece.
        _ambientOn = false; // the spin below replaces the slow drift
        if (Motion.On)
        {
            double at = LockDialTurn.Angle;
            var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
            LockDialTurn.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty,
                new System.Windows.Media.Animation.DoubleAnimation(at, at + 140, TimeSpan.FromMilliseconds(520)) { EasingFunction = ease });
            LockDial.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.16, 0, TimeSpan.FromMilliseconds(520)));
        }
        Motion.Open(LockCard, LockGlow, () =>
        {
            LockView.Visibility = Visibility.Collapsed;
            Motion.Reset(LockCard, LockGlow);
            Motion.SlideIn(Rail, 0);
            Motion.FadeUp(VaultHead, 80);
            Motion.FadeUp(ListCard, 160, 16);
            Motion.FadeUp(DetailCard, 240, 16);
        });
        if (!Motion.On) LockView.Visibility = Visibility.Collapsed;
        VaultView.Visibility = SearchHost.Visibility = TitleActions.Visibility = Visibility.Visible;
        TextureHost.Visibility = Visibility.Visible;
        ClearDetail();
        _page = "vault"; _favOnly = false;
        Analyze();
        ShowPage("vault");
        Search.Focus();
    }

    private void Analyze()
    {
        if (_vault is null) return;
        _health = Health.Analyze(_vault);
        int total = _vault.Entries.Count(x => x.Kind == EntryKind.Login), bad = _health.Issues.Values.Count(i => i != Issue.None);
        int score = total == 0 ? 100 : (int)Math.Round(100.0 * (total - bad) / total);

        BuildNav(bad);
        MiniRing.Gentle = true;
        Motion.CountUp(MiniRing, score);
        Greeting.Text = DateTime.Now.Hour switch
        {
            < 5 => Loc.T("Good night", "İyi geceler"), < 12 => Loc.T("Good morning", "Günaydın"),
            < 18 => Loc.T("Good afternoon", "İyi günler"), < 22 => Loc.T("Good evening", "İyi akşamlar"), _ => Loc.T("Good night", "İyi geceler"),
        };
        FillPills();
        RailVerdict.Text = bad == 0 ? Loc.T("All good", "Her şey yolunda") : Loc.T($"{bad} to improve", $"{bad} iyileştirme");
        BackupLabel.Text = Loc.T("Back up", "Yedekle");
        BackupWhen.Text = _settings.LastBackup is { } lb ? Loc.T($"Last: {lb.LocalDateTime:d}", $"Son: {lb.LocalDateTime:d}") : Loc.T("Not backed up yet", "Henüz yedek yok");
        BackupWhen.SetResourceReference(TextBlock.ForegroundProperty, _settings.LastBackup is null ? "Caution" : "TextFillColorSecondaryBrush");

        FillHealth(score);
        Refresh(_current);
    }

    private void Refresh(Entry? select = null)
    {
        if (_vault is null) return;
        string q = Search.Text.Trim();
        var rows = _vault.Entries
            .Where(e => q.Length == 0 || e.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                     || e.Url.Contains(q, StringComparison.OrdinalIgnoreCase) || e.Username.Contains(q, StringComparison.CurrentCultureIgnoreCase))
            .Where(e => !_favOnly || e.Favorite)
            .OrderByDescending(e => e.Favorite).ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(e => new Row(e, _health?.Of(e) ?? Issue.None)).ToList();
        List.ItemsSource = rows;
        SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        VaultHeader.Text = _favOnly ? Loc.T("Favourites", "Sık kullanılanlar") : Loc.T("Vault", "Kasa");
        int n = _favOnly ? _vault.Entries.Count(e => e.Favorite) : _vault.Entries.Count;
        VaultSummary.Text = q.Length > 0 ? Loc.T($"{rows.Count} of {n} match", $"{n} kayıttan {rows.Count} eşleşme")
                          : _favOnly ? Loc.T($"{n} favourites", $"{n} sık kullanılan")
                          : Loc.T($"{n} logins, encrypted on this PC", $"{n} kayıt, bu bilgisayarda şifreli");
        (EmptyGlyph.Text, EmptyText.Text) = _vault.Entries.Count == 0
            ? ("\uE8D7", Loc.T("No logins yet.\nAdd one, or import from Chrome.", "Henüz kayıt yok.\nYeni ekle ya da Chrome'dan aktar."))
            : _favOnly && q.Length == 0 ? ("\uE734", Loc.T("No favourites yet.\nRight-click a login to add it.", "Henüz sık kullanılan yok.\nEklemek için kayda sağ tıkla."))
            : ("\uE721", Loc.T("Nothing matches.", "Eşleşen kayıt yok."));
        EmptyState.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (select is not null) List.SelectedItem = rows.FirstOrDefault(r => r.Entry == select);
    }

    private void FillPills()
    {
        StatusPills.Children.Clear();
        foreach (var (glyph, text) in new[]
        {
            ("\uE8CD", Loc.T("Offline", "Çevrimdışı")),
            ("\uE72E", "AES-256"),
            ("\uE823", Loc.T($"Locks after {(int)IdleLock.TotalMinutes} min idle", $"{(int)IdleLock.TotalMinutes} dk boşta kalınca kilitlenir")),
        })
        {
            var pill = new Border { CornerRadius = new CornerRadius(11), Padding = new Thickness(9, 3, 11, 3), Margin = new Thickness(0, 0, 6, 0) };
            pill.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var i = new TextBlock { Text = glyph, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
            i.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            i.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            row.Children.Add(i);
            row.Children.Add(new TextBlock { Text = text, FontSize = 12, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            pill.Child = row;
            StatusPills.Children.Add(pill);
        }
        // Backups: a gentle reminder in the same row, only when one is due; one click backs up.
        if (_settings.LastBackup is not { } lb || DateTimeOffset.UtcNow - lb > TimeSpan.FromDays(30))
        {
            var chip = new Button { Style = (Style)FindResource("RowButton"), Padding = new Thickness(0), Margin = new Thickness(0, 0, 6, 0) };
            var b = new Border { CornerRadius = new CornerRadius(11), Padding = new Thickness(9, 3, 11, 3), BorderThickness = new Thickness(1) };
            b.SetResourceReference(Border.BorderBrushProperty, "Caution");
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var i = new TextBlock { Text = "\uE88E", FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
            i.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            i.SetResourceReference(TextBlock.ForegroundProperty, "Caution");
            row.Children.Add(i);
            row.Children.Add(new TextBlock
            {
                Text = _settings.LastBackup is null ? Loc.T("Back up now", "Şimdi yedekle") : Loc.T("Backup is over a month old", "Yedek bir aydan eski"),
                FontSize = 12, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            });
            b.Child = row;
            chip.Content = b;
            chip.Click += (_, _) => OnBackup(chip, new RoutedEventArgs());
            System.Windows.Automation.AutomationProperties.SetName(chip, Loc.T("Back up", "Yedekle"));
            StatusPills.Children.Add(chip);
        }
    }

    // ── Navigation ─────────────────────────────────────────────────────────

    private bool _favOnly;
    private string _page = "vault";
    private bool _building;

    private void BuildNav(int issues)
    {
        if (_vault is null) return;
        _building = true;
        var items = new List<NavRow>
        {
            new("vault", "\uE8F1", Loc.T("Vault", "Kasa"), _vault.Entries.Count.ToString(), shortLabel: Loc.T("Vault", "Kasa")),
            new("fav", "\uE734", Loc.T("Favourites", "Sık kullanılanlar"), _vault.Entries.Count(e => e.Favorite) is int f && f > 0 ? f.ToString() : "", shortLabel: Loc.T("Favourites", "Favoriler")),
            new("health", "\uE95E", Loc.T("Health", "Sağlık"), issues > 0 ? issues.ToString() : "", issues > 0),
            new("gen", "\uE895", Loc.T("Generator", "Parola üretici"), "", shortLabel: Loc.T("Generator", "Üretici")),
            new("security", "\uEA18", Loc.T("Security", "Güvenlik"), ""),
        };
        if (_vault.Trash.Count > 0) items.Add(new("trash", "\uE74D", Loc.T("Trash", "Çöp kutusu"), _vault.Trash.Count.ToString(), shortLabel: Loc.T("Trash", "Çöp")));
        else if (_page == "trash") _page = "vault";
        Nav.ItemsSource = items;
        Nav.SelectedItem = items.First(i => i.Key == _page);
        _building = false;
    }

    private void OnNavigate(object sender, SelectionChangedEventArgs e)
    {
        if (_building || Nav.SelectedItem is not NavRow r) return;
        if (r.Key != _page && !ConfirmLeave())
        {
            _building = true;
            Nav.SelectedItem = (Nav.ItemsSource as IEnumerable<NavRow>)?.FirstOrDefault(i => i.Key == _page);
            _building = false;
            return;
        }
        ShowPage(r.Key);
    }

    private void ShowPage(string key)
    {
        _page = key;
        bool vault = key is "vault" or "fav";
        VaultPage.Visibility = vault ? Visibility.Visible : Visibility.Collapsed;
        HealthPage.Visibility = key == "health" ? Visibility.Visible : Visibility.Collapsed;
        GenPage.Visibility = key == "gen" ? Visibility.Visible : Visibility.Collapsed;
        SecurityView.Visibility = key == "security" ? Visibility.Visible : Visibility.Collapsed;
        TrashPage.Visibility = key == "trash" ? Visibility.Visible : Visibility.Collapsed;
        if (key == "trash") FillTrash();
        if (vault && _favOnly != (key == "fav")) { _favOnly = key == "fav"; Refresh(_current); }
        if (key == "security") FillSecurity();
        Motion.FadeUp(key switch { "health" => HealthPage, "gen" => GenPage, "security" => SecurityView, "trash" => TrashPage, _ => VaultPage }, 0, 8, 260);
        if (key == "gen" && _generated.Length == 0) NewGenerated();
        if (Nav.SelectedItem is not NavRow { } sel || sel.Key != key)
            Nav.SelectedItem = (Nav.ItemsSource as IEnumerable<NavRow>)?.FirstOrDefault(i => i.Key == key);
    }

    private void FillTrash()
    {
        if (_vault is null) return;
        var rows = _vault.Trash.Select(e => new Row(e, Issue.None)).ToList();
        TrashList.ItemsSource = rows;
        TrashHeader.Text = Loc.T("Trash", "Çöp kutusu");
        TrashSummary.Text = Loc.T("Deleted logins stay here for 30 days, then go for good.", "Silinen kayıtlar 30 gün burada kalır, sonra kalıcı olarak silinir.");
        EmptyTrash.Content = Loc.T("Empty trash", "Çöp kutusunu boşalt");
        EmptyTrash.IsEnabled = rows.Count > 0;
    }

    private void OnRestore(object sender, RoutedEventArgs e)
    {
        if (_vault is null || (sender as FrameworkElement)?.Tag is not Row r) return;
        _vault.Restore(r.Entry); _vault.Save();
        ShowToast(Loc.T($"{r.Title} is back", $"{r.Title} geri geldi"));
        Analyze(); FillTrash();
        if (_vault.Trash.Count == 0) OpenEntry(r.Entry);
    }

    private void OnPurge(object sender, RoutedEventArgs e)
    {
        if (_vault is null || (sender as FrameworkElement)?.Tag is not Row r) return;
        if (Dialog.Show(this, Loc.T($"Delete {r.Title} for good?\n\nIt can't be brought back.", $"{r.Title} kalıcı olarak silinsin mi?\n\nGeri getirilemez."),
                "Sesame", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No,
                yes: Loc.T("Delete for good", "Kalıcı olarak sil"), no: Loc.T("Keep", "Kalsın")) != MessageBoxResult.Yes) return;
        _vault.Purge(r.Entry); _vault.Save();
        Analyze(); FillTrash();
    }

    private void OnEmptyTrash(object sender, RoutedEventArgs e)
    {
        if (_vault is null) return;
        int n = _vault.Trash.Count;
        if (n == 0 || Dialog.Show(this, Loc.T($"Delete {n} logins for good?\n\nThey can't be brought back.", $"{n} kayıt kalıcı olarak silinsin mi?\n\nGeri getirilemez."),
                "Sesame", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No,
                yes: Loc.T("Empty trash", "Çöp kutusunu boşalt"), no: Loc.T("Keep", "Kalsın")) != MessageBoxResult.Yes) return;
        foreach (var t in _vault.Trash) _vault.Purge(t);
        _vault.Save();
        Analyze(); ShowPage("vault");
    }

    // ── Password history ───────────────────────────────────────────────────

    private void FillHistory(Entry e, bool isNew)
    {
        HistoryList.Children.Clear();
        HistoryList.Visibility = Visibility.Collapsed;
        HistoryChevron.Text = "\uE76C";
        int n = isNew ? 0 : e.History.Count;
        HistoryToggle.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        HistoryLabel.Text = Loc.T($"Earlier passwords ({n})", $"Önceki parolalar ({n})");
    }

    private void OnHistoryToggle(object sender, RoutedEventArgs e)
    {
        if (_vault is null || _current is null) return;
        bool open = HistoryList.Visibility != Visibility.Visible;
        HistoryList.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        HistoryChevron.Text = open ? "\uE70D" : "\uE76C";
        if (!open || HistoryList.Children.Count > 0) return;
        foreach (var v in _current.History)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
            var copy = new Button { Width = 36, Height = 30, Padding = new Thickness(0), Margin = new Thickness(8, 0, 0, 0) };
            var glyph = new TextBlock { Text = "\uE8C8", FontSize = 13 };
            glyph.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            copy.Content = glyph;
            ToolTipService.SetToolTip(copy, Loc.T("Copy this password", "Bu parolayı kopyala"));
            System.Windows.Automation.AutomationProperties.SetName(copy, Loc.T("Copy earlier password", "Önceki parolayı kopyala"));
            var entry = _current; var version = v;
            copy.Click += async (_, _) =>
            {
                if (_vault is null || !await MayRevealAsync(entry)) return;
                CopiedToast(SecureClipboard.CopySecret(_vault.RevealHistory(entry, version)), Loc.T("Copied — clears in 20 s", "Kopyalandı — 20 sn sonra silinir"));
            };
            DockPanel.SetDock(copy, Dock.Right);
            row.Children.Add(copy);
            var t = new TextBlock { Text = "•••••••••••   " + Loc.T($"used until {v.Until.LocalDateTime:d}", $"{v.Until.LocalDateTime:d} tarihine kadar"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            row.Children.Add(t);
            HistoryList.Children.Add(row);
        }
    }

    private void OnRailCard(object sender, RoutedEventArgs e) => ShowPage("health");

    // ── Health page ────────────────────────────────────────────────────────

    private void FillHealth(int score)
    {
        if (_vault is null || _health is null) return;
        Motion.CountUp(BigRing, score, 1100);
        int weak = _health.Count(Issue.Weak), reused = _health.Count(Issue.Reused), old = _health.Count(Issue.Old);
        HealthStats.Set(
        [
            new("\uE8D7", _vault.Entries.Count(x => x.Kind == EntryKind.Login).ToString(), Loc.T("Logins", "Giriş"), Tone.Accent),
            new("\uE7BA", weak.ToString(), Loc.T("Weak", "Zayıf"), Tone.Caution),
            new("\uE8C8", reused.ToString(), Loc.T("Reused", "Tekrar kullanılan"), Tone.Caution),
            new("\uE823", old.ToString(), Loc.T("Over a year old", "1 yıldan eski"), Tone.Caution),
        ]);
        var rows = _vault.Entries.Where(e => _health.Of(e) != Issue.None)
            .OrderByDescending(e => (int)_health.Of(e)).ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(e => new Row(e, _health.Of(e))).ToList();
        HealthList.ItemsSource = rows;
        TourButton.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        TourButton.Content = _tour ? Loc.T("Next one", "Sıradaki") : Loc.T("Fix them one by one", "Tek tek düzelt");
        RecordScore(score);
        HealthEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        HealthHeader.Text = rows.Count == 0 ? Loc.T("All in good shape", "Hepsi sağlam")
                          : rows.Count == 1 ? Loc.T("One password to improve", "Bir parola iyileşebilir")
                          : Loc.T($"{rows.Count} passwords to improve", $"{rows.Count} parola iyileşebilir");
        HealthSummary.Text = rows.Count == 0
            ? Loc.T("Every password is strong, unique and fresh.", "Bütün parolalar güçlü, tek ve güncel.")
            : Loc.T("Weakest first: a new password is ready each time, then change it on the site too.",
                    "En zayıfından başla: her seferinde yeni bir parola hazır olur, sonra sitede de değiştir.");
    }

    // ── Fix tour and progress ──────────────────────────────────────────────

    private bool _tour;

    private Entry? NextToFix() => _vault is null || _health is null ? null
        : _vault.Entries.Where(e => _health.Of(e) != Issue.None).OrderByDescending(e => (int)_health.Of(e)).ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase).FirstOrDefault();

    /// <summary>Walks the worst passwords first: open, a new password is ready, save, and the next one is a click away.</summary>
    private void OnTour(object sender, RoutedEventArgs e)
    {
        if (NextToFix() is not { } next) { _tour = false; return; }
        _tour = true;
        OpenEntry(next);
        ShowToast(Loc.T("Change it on the site too, then save here.", "Sitede de değiştir, sonra burada kaydet."), 6);
    }

    /// <summary>After a save during the tour: say what's left and offer the next one.</summary>
    private void TourStep()
    {
        if (!_tour) return;
        int left = _health?.Issues.Values.Count(i => i != Issue.None) ?? 0;
        if (left == 0) { _tour = false; ShowToast(Loc.T("All fixed. Nice work.", "Hepsi düzeldi. Harika."), 5); return; }
        ShowToast(Loc.T($"Saved. {left} to go.", $"Kaydedildi. {left} tane kaldı."), 8,
                  action: (Loc.T("Next one", "Sıradaki"), () => OnTour(this, new RoutedEventArgs())));
    }

    private void RecordScore(int score)
    {
        if (_vault is null || _vault.Entries.Count(x => x.Kind == EntryKind.Login) == 0) { ScoreTrend.Text = ""; return; }
        string today = DateTime.Now.ToString("yyyy-MM-dd");
        if (!_settings.ScoreHistory.TryGetValue(today, out int had) || had != score)
        {
            _settings.ScoreHistory[today] = score;
            foreach (var old in _settings.ScoreHistory.Keys.Where(k => string.CompareOrdinal(k, DateTime.Now.AddDays(-90).ToString("yyyy-MM-dd")) < 0).ToList())
                _settings.ScoreHistory.Remove(old);
            try { _settings.Save(Dir); } catch { /* progress is a nicety */ }
        }
        // Compare with the oldest score from the last 30 days.
        string from = DateTime.Now.AddDays(-30).ToString("yyyy-MM-dd");
        var earlier = _settings.ScoreHistory.Where(kv => string.CompareOrdinal(kv.Key, from) >= 0 && kv.Key != today).Select(kv => (int?)kv.Value).FirstOrDefault();
        int diff = earlier is { } p ? score - p : 0;
        ScoreTrend.Text = earlier is null ? "" : diff > 0 ? Loc.T($"▲ {diff} points this month", $"▲ Bu ay {diff} puan arttı")
                        : diff < 0 ? Loc.T($"▼ {-diff} points this month", $"▼ Bu ay {-diff} puan düştü")
                        : Loc.T("Same as earlier this month", "Ay başından beri aynı");
        ScoreTrend.Foreground = (Brush)FindResource(diff > 0 ? "Success" : diff < 0 ? "Caution" : "TextFillColorSecondaryBrush");
    }

    private void OnHealthFix(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is Row r) OpenEntry(r.Entry);
    }

    private void OnHealthOpen(object sender, MouseButtonEventArgs e) { if (HealthList.SelectedItem is Row r) OpenEntry(r.Entry); }
    private void OnHealthKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter && HealthList.SelectedItem is Row r) OpenEntry(r.Entry); }

    private void OpenEntry(Entry entry)
    {
        if (!ConfirmLeave()) return;
        Search.Clear();
        ShowPage("vault");
        Refresh(entry);
        List.ScrollIntoView(List.SelectedItem);
        // "Fix" lands straight in editing, with a fresh strong password ready to save.
        if (_current == entry) { OnEdit(this, new RoutedEventArgs()); SetPassword(PasswordGenerator.Generate()); ShowPlain(true); }
    }

    // ── Generator page ─────────────────────────────────────────────────────

    private string _generated = "";

    private void NewGenerated()
    {
        int len = (int)GenLength.Value;
        bool sym = GenSymbols.IsChecked == true;
        bool words = GenModeWords.IsChecked == true;
        _generated = words ? PasswordGenerator.Words(len, Loc.Tr ? "tr" : "en") : PasswordGenerator.Generate(len, sym);
        Colorize(GenOutput, _generated);
        Motion.FadeUp(GenOutput, 0, 6, 220);
        GenLengthValue.Text = len.ToString();
        // Words: each draws from a list (TR ~600, EN 1296), plus one digit placed at random.
        double bits = words ? len * Math.Log2(Loc.Tr ? 597 : 1296) + Math.Log2(8 * len) : len * Math.Log2(sym ? 79 : 56);
        GenStrength.Text = bits >= 128 ? Loc.T("Very strong", "Çok güçlü") : bits >= 90 ? Loc.T("Strong", "Güçlü") : Loc.T("Good", "İyi");
        double f = Math.Clamp(bits / 160, 0.08, 1);
        GenFill.Width = new GridLength(f, GridUnitType.Star);
        GenRest.Width = new GridLength(1 - f, GridUnitType.Star);
        GenBar.SetResourceReference(Border.BackgroundProperty, bits >= 90 ? "Success" : "Accent");
    }

    private void OnGenOptions(object sender, RoutedEventArgs e) { if (IsLoaded) NewGenerated(); }

    /// <summary>Words are easier to read out and type; characters are shorter for the same strength.</summary>
    private void OnGenMode(object sender, RoutedEventArgs e)
    {
        if (GenLength is null || GenSymbols is null) return;
        bool words = GenModeWords.IsChecked == true;
        GenLength.ValueChanged -= OnGenOptions;
        (GenLength.Minimum, GenLength.Maximum, GenLength.Value) = words ? (4, 8, 5) : (12, 48, 20);
        GenLength.ValueChanged += OnGenOptions;
        GenLengthLabel.Text = words ? Loc.T("Words", "Kelime sayısı") : Loc.T("Length", "Uzunluk");
        GenSymbols.Visibility = words ? Visibility.Collapsed : Visibility.Visible;
        if (IsLoaded) NewGenerated();
    }
    private void OnGenNew(object sender, RoutedEventArgs e) => NewGenerated();
    private void OnGenCopy(object sender, RoutedEventArgs e) =>
        CopiedToast(SecureClipboard.CopySecret(_generated), Loc.T("Copied — clears in 20 s", "Kopyalandı — 20 sn sonra silinir"));

    private void OnSearch(object sender, TextChangedEventArgs e) => Refresh(_current);

    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down && List.Items.Count > 0) { List.SelectedIndex = 0; (List.ItemContainerGenerator.ContainerFromIndex(0) as UIElement)?.Focus(); e.Handled = true; }
        else if (e.Key == Key.Enter && List.Items.Count > 0) { List.SelectedIndex = 0; CopyPassword(((Row)List.Items[0]).Entry); e.Handled = true; }
        else if (e.Key == Key.Escape) { if (Search.Text.Length > 0) Search.Clear(); else WindowState = WindowState.Minimized; }
    }

    private void OnListKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && List.SelectedItem is Row r) { CopyPassword(r.Entry); e.Handled = true; }
    }

    /// <summary>Narrow windows: the rail folds to icons and the list gets narrower, like Kestrel.</summary>
    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool narrow = ActualWidth < 1000;
        // The dial sits low and right, about a third of it off the window, like Kestrel's terrain.
        Canvas.SetLeft(Texture, ActualWidth - Texture.Width * 0.62);
        Canvas.SetTop(Texture, ActualHeight - Texture.Height * 0.58);
        ListColumn.Width = new GridLength(ActualWidth < 860 ? 260 : 340);
        LockLabel.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        ToolTipService.SetToolTip(LockButton, LockLabel.Text);
        System.Windows.Automation.AutomationProperties.SetName(LockButton, LockLabel.Text);

    }

    private void OnListRightDown(object sender, MouseButtonEventArgs e)
    {
        // Right-click selects the row under the cursor first, like Explorer.
        if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(List, d) is ListBoxItem item) item.IsSelected = true;
    }

    private void OnListMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (List.SelectedItem is not Row r) { e.Handled = true; return; }
        MenuFav.Header = r.Entry.Favorite ? Loc.T("Remove from favourites", "Sık kullanılandan çıkar") : Loc.T("Add to favourites", "Sık kullanılana ekle");
        MenuOpen.IsEnabled = OriginMatch.Host(r.Entry.Url) is not null;
    }

    private void OnMenuCopyUser(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is Row r && r.Entry.Username.Length > 0) CopiedToast(SecureClipboard.CopySecret(r.Entry.Username), Loc.T("Username copied", "Kullanıcı adı kopyalandı"));
    }

    private void OnMenuCopyPwd(object sender, RoutedEventArgs e) { if (List.SelectedItem is Row r) CopyPassword(r.Entry); }

    private void OnMenuOpenSite(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is Row r && OriginMatch.Host(r.Entry.Url) is not null)
            SystemChecks.Open(r.Entry.Url.Contains("://") ? r.Entry.Url : "https://" + r.Entry.Url);
    }

    private void OnMenuFav(object sender, RoutedEventArgs e)
    {
        if (_vault is null || List.SelectedItem is not Row r) return;
        r.Entry.Favorite = !r.Entry.Favorite;
        _vault.Save();
        Refresh(r.Entry);
        if (_current == r.Entry) FFav.IsChecked = r.Entry.Favorite;
    }

    private void OnMenuDelete(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is Row r) { Edit(r.Entry, isNew: false); OnDelete(sender, e); }
    }

    private void OnFindCmd(object sender, ExecutedRoutedEventArgs e) { if (_vault is not null) { Search.Focus(); Search.SelectAll(); } }

    private bool _editing, _reselecting;
    private string _snapshot = "";

    private void OnSelect(object sender, SelectionChangedEventArgs e)
    {
        if (_reselecting || List.SelectedItem is not Row r || r.Entry == _current) return;
        if (!ConfirmLeave())
        {
            // Stay on the login being edited.
            _reselecting = true;
            List.SelectedItem = (List.ItemsSource as IEnumerable<Row>)?.FirstOrDefault(x => x.Entry == _current);
            _reselecting = false;
            return;
        }
        Edit(r.Entry, isNew: false);
    }

    private void OnNew(object sender, RoutedEventArgs e)
    {
        // The button offers every kind; Ctrl+N goes straight to a login.
        if (sender == NewButton && _vault is not null)
        {
            var menu = new ContextMenu { PlacementTarget = NewButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (var k in Enum.GetValues<EntryKind>())
            {
                var item = new MenuItem { Header = KindName(k), Icon = new TextBlock { Text = KindGlyph(k), FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 14 } };
                item.Click += (_, _) => NewOf(k);
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
            return;
        }
        NewOf(EntryKind.Login);
    }

    private void NewOf(EntryKind kind)
    {
        if (_vault is null || !ConfirmLeave()) return;
        if (_page is not ("vault" or "fav")) ShowPage("vault");
        _reselecting = true; List.SelectedItem = null; _reselecting = false;
        Edit(new Entry { Kind = kind }, isNew: true);
        if (kind is EntryKind.Login or EntryKind.Wifi) SetPassword(PasswordGenerator.Generate());
        FTitle.Focus();
    }

    private string Snapshot() =>
        string.Join("\u0001", FTitle.Text, FUrl.Text, FUser.Text, FNotes.Text, FTotp.Text, FExtra.Text, FPin.Text, FFav.IsChecked, FCritical.IsChecked);

    /// <summary>True when the form holds something the user would lose.</summary>
    private bool IsDirty => _editing && _current is not null &&
        (_isNew ? (FTitle.Text + FUrl.Text + FUser.Text + FNotes.Text).Trim().Length > 0 : _pwdDirty || Snapshot() != _snapshot);

    /// <summary>Asks before unsaved changes are thrown away. False means "stay here".</summary>
    private bool ConfirmLeave()
    {
        if (!IsDirty) return true;
        string name = FTitle.Text.Trim().Length > 0 ? FTitle.Text.Trim() : Loc.T("this login", "bu kayıt");
        var answer = Dialog.Show(this,
            Loc.T($"Save changes to {name}?\n\nIf you don't, your changes will be lost.", $"{name} değişiklikleri kaydedilsin mi?\n\nKaydetmezsen değişiklikler kaybolur."),
            "Sesame", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes,
            yes: Loc.T("Save", "Kaydet"), no: Loc.T("Don't save", "Kaydetme"));
        if (answer == MessageBoxResult.Cancel) return false;
        if (answer == MessageBoxResult.Yes) return SaveCurrent();
        _editing = false;
        return true;
    }

    /// <summary>Viewing shows a login as plain text with Copy first; editing turns the fields into inputs.</summary>
    private void SetMode(bool editing)
    {
        _editing = editing;
        foreach (var tb in new[] { FTitle, FUrl, FUser, FNotes, FPwdPlain })
        {
            tb.IsReadOnly = !editing;
            if (editing) { tb.ClearValue(Control.BackgroundProperty); tb.ClearValue(Control.BorderThicknessProperty); }
            else { tb.Background = Brushes.Transparent; tb.BorderThickness = new Thickness(0); }
        }
        FPwd.IsHitTestVisible = FPwd.Focusable = editing;
        if (editing) { FPwd.ClearValue(Control.BackgroundProperty); FPwd.ClearValue(Control.BorderThicknessProperty); }
        else { FPwd.Background = Brushes.Transparent; FPwd.BorderThickness = new Thickness(0); }
        GenPwd.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        // Viewing shows these as facts, not as greyed-out boxes.
        FFav.Visibility = FCritical.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        FCritical.IsEnabled = _helloSupported;
        ProtectedChip.Visibility = !editing && _current is { Critical: true } ? Visibility.Visible : Visibility.Collapsed;
        CriticalHint.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        TitleRow.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        NotesRow.Visibility = editing || FNotes.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        TotpRow.Visibility = editing || _totp is not null ? Visibility.Visible : Visibility.Collapsed;
        TotpView.Visibility = editing ? Visibility.Collapsed : Visibility.Visible;
        FTotp.Visibility = TotpHint.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        TickTotp();
        ViewActions.Visibility = editing ? Visibility.Collapsed : Visibility.Visible;
        EditActions.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        DeleteButton.Visibility = editing && !_isNew ? Visibility.Visible : Visibility.Collapsed;
        OpenSite.IsEnabled = OriginMatch.Host(FUrl.Text) is not null;
        BigCopyUser.IsEnabled = FUser.Text.Length > 0;
        UpdateSealedHint();
        ApplyKind(editing);
    }

    private EntryKind Kind => _current?.Kind ?? EntryKind.Login;

    internal static string KindName(EntryKind k) => k switch
    {
        EntryKind.Note => Loc.T("Secure note", "Gizli not"),
        EntryKind.Card => Loc.T("Card", "Kart"),
        EntryKind.Wifi => "Wi-Fi",
        EntryKind.Identity => Loc.T("ID", "Kimlik"),
        _ => Loc.T("Login", "Giriş"),
    };

    internal static string KindGlyph(EntryKind k) => k switch
    {
        EntryKind.Note => "\uE70B", EntryKind.Card => "\uE8C7", EntryKind.Wifi => "\uE701", EntryKind.Identity => "\uE779", _ => "\uE8D7",
    };

    private string CopyMainLabel() => Kind switch
    {
        EntryKind.Card => Loc.T("Copy card number", "Kart numarasını kopyala"),
        EntryKind.Identity => Loc.T("Copy ID number", "Kimlik numarasını kopyala"),
        _ => Loc.T("Copy password", "Parolayı kopyala"),
    };

    /// <summary>One detail card for every kind: each shows only the fields it needs, with its own words.</summary>
    private void ApplyKind(bool editing)
    {
        var k = Kind;
        bool login = k == EntryKind.Login, note = k == EntryKind.Note;
        static Visibility V(bool b) => b ? Visibility.Visible : Visibility.Collapsed;
        LTitle.Text = k switch
        {
            EntryKind.Card => Loc.T("Card name", "Kart adı"),
            EntryKind.Wifi => Loc.T("Network name", "Ağ adı"),
            EntryKind.Identity => Loc.T("Document", "Belge"),
            EntryKind.Note => Loc.T("Title", "Başlık"),
            _ => Loc.T("Name", "Ad"),
        };
        LUser.Text = k switch
        {
            EntryKind.Card => Loc.T("Name on card", "Kart üzerindeki ad"),
            EntryKind.Identity => Loc.T("Full name", "Ad soyad"),
            _ => Loc.T("Username or email", "Kullanıcı adı veya e-posta"),
        };
        LPwd.Text = k switch
        {
            EntryKind.Card => Loc.T("Card number", "Kart numarası"),
            EntryKind.Identity => Loc.T("ID number", "Kimlik numarası"),
            _ => Loc.T("Password", "Parola"),
        };
        LExtra.Text = k == EntryKind.Card ? Loc.T("Expiry (MM/YY)", "Son kullanma (AA/YY)") : Loc.T("Valid until", "Geçerlilik tarihi");
        LPin.Text = "CVV";
        LNotes.Text = note ? Loc.T("Note", "Not") : Loc.T("Notes", "Notlar");
        // A note, card or ID has no title elsewhere on the card, so its name stays editable-looking only in edit.
        TitleRow.Visibility = V(editing);
        LUrl.Visibility = FUrl.Visibility = V(login);
        LUser.Visibility = UserGrid.Visibility = V(k is EntryKind.Login or EntryKind.Card or EntryKind.Identity);
        LPwd.Visibility = PwdGrid.Visibility = V(!note);
        GenPwd.Visibility = V(editing && k is EntryKind.Login or EntryKind.Wifi);
        PwdMeta.Visibility = V(login);
        if (!login) HistoryToggle.Visibility = HistoryList.Visibility = Visibility.Collapsed;
        ExtraRow.Visibility = V(k is EntryKind.Card or EntryKind.Identity && (editing || FExtra.Text.Length > 0));
        PinRow.Visibility = V(k == EntryKind.Card && (editing || FPin.Text.Length > 0));
        PinView.Visibility = V(!editing);
        FPin.Visibility = V(editing);
        FExtra.IsReadOnly = !editing;
        if (editing) { FExtra.ClearValue(Control.BackgroundProperty); FExtra.ClearValue(Control.BorderThicknessProperty); }
        else { FExtra.Background = Brushes.Transparent; FExtra.BorderThickness = new Thickness(0); }
        if (!login) TotpRow.Visibility = Visibility.Collapsed;
        NotesRow.Visibility = V(editing || FNotes.Text.Length > 0 || note);
        FNotes.MinHeight = note ? 180 : 72;
        BigCopyPwd.Visibility = V(!note);
        BigCopyPwdLabel.Text = CopyMainLabel();
        BigCopyUser.Visibility = V(login);
        OpenSite.Visibility = V(login);
        if (_isNew) DetailHeading.Text = Loc.T($"New {KindName(k).ToLowerInvariant()}", $"Yeni {KindName(k).ToLower(new System.Globalization.CultureInfo("tr-TR"))}");
        if (_isNew) DetailInitial.Text = k == EntryKind.Login ? "+" : DetailInitial.Text;
    }

    private async void OnCopyPin(object sender, RoutedEventArgs e)
    {
        if (_vault is null || _current is not { } c || !await MayRevealAsync(c) || _vault is null) return;
        string pin = _editing ? FPin.Text : _vault.RevealPin(c);
        if (pin.Length > 0) CopiedToast(SecureClipboard.CopySecret(pin), Loc.T("CVV copied", "CVV kopyalandı"));
    }

    private void OnEdit(object sender, RoutedEventArgs e) { SetMode(true); _snapshot = Snapshot(); FUrl.Focus(); }

    private void OnCancelEdit(object sender, RoutedEventArgs e)
    {
        _editing = false;
        if (_isNew || _current is null) { _current = null; ClearDetail(); }
        else Edit(_current, isNew: false);
    }

    private void OnDetailKey(object sender, KeyEventArgs e)
    {
        if (!_editing) return;
        if (e.Key == Key.Escape) { OnCancelEdit(sender, e); e.Handled = true; }
        else if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) { SaveCurrent(); e.Handled = true; }
    }

    private void OnOpenSite(object sender, RoutedEventArgs e)
    {
        if (_current is { } c && OriginMatch.Host(c.Url) is not null) SystemChecks.Open(c.Url.Contains("://") ? c.Url : "https://" + c.Url);
    }

    private void Edit(Entry e, bool isNew)
    {
        _current = e;
        _isNew = isNew;
        DetailHeading.Text = isNew ? Loc.T("New login", "Yeni kayıt") : e.Title;
        DetailHost.Text = isNew ? "" : OriginMatch.Host(e.Url) ?? e.Username;
        var tile = new Row(e, Issue.None);
        DetailTile.Background = isNew ? (Brush)FindResource("AccentSoft") : tile.SolidBrush;
        DetailBanner.Background = new LinearGradientBrush(isNew ? Color.FromArgb(0x50, 0x4F, 0xB3, 0xA9) : tile.Wash(0x5A), Colors.Transparent, 90);
        DetailInitial.Text = isNew ? "+" : tile.Initial;
        DetailInitial.Foreground = isNew ? (Brush)FindResource("Accent") : Brushes.White;
        if (_current != _lastShown) { _lastShown = _current; Motion.FadeUp(Detail, 0, 8, 240); }
        FTitle.Text = e.Title;
        FUrl.Text = e.Url;
        FUser.Text = e.Username;
        FFav.IsChecked = e.Favorite;
        FCritical.IsChecked = e.Critical;
        CriticalHint.Text = _helloSupported
            ? Loc.T("For key accounts like email and bank.", "E-posta, banka gibi önemli hesaplar için.")
            : Loc.T("Set up Windows Hello first.", "Önce Windows Hello'yu kur.");
        // The password stays sealed until it is shown or copied.
        SetPassword("");
        _pwdDirty = false;
        UpdateSealedHint();
        FNotes.Text = isNew || _vault is null ? "" : _vault.RevealNotes(e);
        FTotp.Text = isNew || _vault is null ? "" : _vault.RevealTotp(e);
        FExtra.Text = e.Extra;
        FPin.Text = isNew || _vault is null ? "" : _vault.RevealPin(e);
        _totp = Totp.Parse(FTotp.Text);
        PwdMeta.Text = isNew ? "" : Loc.T($"Last changed {e.PasswordChanged.LocalDateTime:d}", $"Son değişiklik {e.PasswordChanged.LocalDateTime:d}");
        FillHistory(e, isNew);
        var issue = isNew ? Issue.None : _health?.Of(e) ?? Issue.None;
        IssueText.Text = IssueSentence(issue);
        IssueRow.Visibility = issue == Issue.None ? Visibility.Collapsed : Visibility.Visible;
        ShowPlain(false);
        SetMode(isNew);
        _snapshot = Snapshot();
        ShowPane(Detail);
    }

    private Entry? _lastShown;

    private void ShowPane(UIElement? pane)
    {
        Detail.Visibility = DetailBanner.Visibility = pane == Detail ? Visibility.Visible : Visibility.Collapsed;
        NoSelection.Visibility = pane is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ClearDetail()
    {
        FTitle.Clear(); FUrl.Clear(); FUser.Clear(); FNotes.Clear(); FTotp.Clear(); FExtra.Clear(); FPin.Clear(); _totp = null; SetPassword(""); ShowPlain(false);
        ShowPane(null);
    }

    private void OnSave(object sender, RoutedEventArgs e) => SaveCurrent();

    private bool SaveCurrent()
    {
        if (_vault is null || _current is null) return false;
        if (FTitle.Text.Trim().Length == 0 && (Kind != EntryKind.Login || FUrl.Text.Trim().Length == 0))
        {
            ShowToast(Kind == EntryKind.Login ? Loc.T("Add a name or a website, then save.", "Bir ad ya da site yaz, sonra kaydet.")
                                              : Loc.T("Add a name, then save.", "Bir ad yaz, sonra kaydet."), problem: true);
            FTitle.Focus();
            return false;
        }
        string totpText = FTotp.Text.Trim();
        if (totpText.Length > 0 && Totp.Parse(totpText) is null)
        {
            ShowToast(Loc.T("That 2FA key doesn't look right. Paste it again from the site.", "Bu 2FA anahtarı doğru görünmüyor. Siteden tekrar yapıştır."), problem: true);
            FTotp.Focus();
            return false;
        }
        var entry = _current;
        entry.Title = FTitle.Text.Trim().Length > 0 ? FTitle.Text.Trim() : OriginMatch.Host(FUrl.Text) ?? FUrl.Text.Trim();
        entry.Url = FUrl.Text.Trim();
        entry.Username = FUser.Text.Trim();
        entry.Favorite = FFav.IsChecked == true;
        entry.Critical = FCritical.IsChecked == true && _helloSupported;
        string? pwd = _pwdDirty ? CurrentPasswordText() : null;
        if (_isNew) _vault.Add(entry, pwd ?? "", FNotes.Text);
        else _vault.Update(entry, pwd, FNotes.Text);
        entry.Extra = FExtra.Text.Trim();
        if (FPin.Text.Trim() != _vault.RevealPin(entry)) _vault.SetPin(entry, FPin.Text.Trim());
        if (totpText != _vault.RevealTotp(entry)) _vault.SetTotp(entry, totpText);
        try { _vault.Save(); }
        catch (Exception ex)
        {
            ShowToast(Loc.T("Couldn't save. Your changes are still here — try again. ", "Kaydedilemedi. Değişikliklerin duruyor, tekrar dene. ") + ex.Message, problem: true);
            return false;
        }
        _isNew = false;
        _editing = false;
        Analyze();
        Edit(entry, isNew: false);
        if (_tour) TourStep(); else ShowToast(Loc.T("Saved", "Kaydedildi"));
        return true;
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        if (_vault is null || _current is null || _isNew) return;
        // Deleting moves to the trash, so it needs no question, only a way back.
        var gone = _current;
        _vault.Remove(gone);
        _vault.Save();
        _editing = false;
        _current = null;
        ClearDetail();
        Analyze();
        ShowToast(Loc.T($"{gone.Title} moved to the trash", $"{gone.Title} çöp kutusuna taşındı"), 6,
            action: (Loc.T("Undo", "Geri al"), () => { if (_vault is null) return; _vault.Restore(gone); _vault.Save(); Analyze(); OpenEntry(gone); }));
    }

    private static string IssueSentence(Issue i) => IssueSentence(i, hint: true);

    private static string IssueSentence(Issue i, bool hint)
    {
        var parts = new List<string>();
        if (i.HasFlag(Issue.Weak)) parts.Add(Loc.T("Weak", "Zayıf"));
        if (i.HasFlag(Issue.Reused)) parts.Add(Loc.T("Used elsewhere too", "Başka yerde de kullanılıyor"));
        if (i.HasFlag(Issue.Old)) parts.Add(Loc.T("Over a year old", "1 yıldan eski"));
        return parts.Count == 0 ? "" : string.Join(" · ", parts) + (hint ? Loc.T(" — worth changing", " — değiştirmek iyi olur") : "");
    }

    // ── Password field ─────────────────────────────────────────────────────

    private string CurrentPasswordText() => FPwdPlain.Visibility == Visibility.Visible ? FPwdPlain.Text : FPwd.Password;

    private void SetPassword(string value)
    {
        _syncingPwd = true;
        FPwd.Password = value;
        FPwdPlain.Text = value;
        _syncingPwd = false;
        _pwdDirty = value.Length > 0;
        UpdateSealedHint();
    }

    /// <summary>A saved password that hasn't been opened shows as dots, so the field never looks empty.</summary>
    private void UpdateSealedHint()
    {
        bool sealedNow = !_isNew && _current is { SealedPassword.Length: > 0 } && FPwd.Password.Length == 0 && FPwd.Visibility == Visibility.Visible;
        PwdSealed.Visibility = sealedNow ? Visibility.Visible : Visibility.Collapsed;
        System.Windows.Automation.AutomationProperties.SetName(FPwd,
            sealedNow ? Loc.T("Password, saved and hidden", "Parola, kayıtlı ve gizli") : Loc.T("Password", "Parola"));
    }

    /// <summary>Critical entries need Windows Hello before their password is opened.</summary>
    private async Task<bool> MayRevealAsync(Entry e) =>
        !e.Critical || await Hello.ConfirmAsync(Hwnd, Loc.T($"Sesame: open the password for {e.Title}", $"Sesame: {e.Title} parolasını aç"));

    private void OnPwdChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingPwd) return;
        _syncingPwd = true; FPwdPlain.Text = FPwd.Password; _syncingPwd = false;
        _pwdDirty = true;
        UpdateSealedHint();
    }

    private void OnPwdPlainChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingPwd) return;
        _syncingPwd = true; FPwd.Password = FPwdPlain.Text; _syncingPwd = false;
        _pwdDirty = true;
    }

    private async void OnShowPwd(object sender, RoutedEventArgs e)
    {
        bool show = FPwd.Visibility == Visibility.Visible;
        if (show && !_pwdDirty && !_isNew && _vault is not null && _current is { } entry)
        {
            if (!await MayRevealAsync(entry) || _vault is null || _current != entry) return;
            SetPassword(_vault.RevealPassword(entry));
            _pwdDirty = false;
        }
        ShowPlain(show);
    }

    private void ShowPlain(bool show)
    {
        // Viewing: a revealed password is drawn in colour, digits and symbols apart from letters (no 0/O or l/1 guessing).
        bool coloured = show && !_editing;
        PwdColored.Visibility = coloured ? Visibility.Visible : Visibility.Collapsed;
        if (coloured) Colorize(PwdColored, FPwdPlain.Text); else PwdColored.Inlines.Clear();
        bool plain = show && _editing;
        FPwdPlain.Visibility = plain ? Visibility.Visible : Visibility.Collapsed;
        FPwd.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        ShowIcon.Text = show ? "\uED1A" : "\uE7B3";
        UpdateSealedHint();
    }

    /// <summary>Letters in the text colour, digits in blue, symbols in teal.</summary>
    private static void Colorize(TextBlock tb, string text)
    {
        tb.Inlines.Clear();
        foreach (char c in text)
        {
            var run = new System.Windows.Documents.Run(c.ToString());
            if (char.IsDigit(c)) run.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Info");
            else if (!char.IsLetter(c)) run.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Accent");
            tb.Inlines.Add(run);
        }
        System.Windows.Automation.AutomationProperties.SetName(tb, text);
    }

    private void OnGenerate(object sender, RoutedEventArgs e)
    {
        SetPassword(PasswordGenerator.Generate());
        ShowPlain(true);
        ShowToast(Loc.T("New password — press Save", "Yeni parola — Kaydet'e bas"));
    }

    private void OnCopyPwd(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;
        if (_pwdDirty || _isNew) CopiedToast(SecureClipboard.CopySecret(CurrentPasswordText()), Loc.T("Copied — clears in 20 s", "Kopyalandı — 20 sn sonra silinir"));
        else CopyPassword(_current);
    }

    private async void CopyPassword(Entry e)
    {
        if (_vault is null || !await MayRevealAsync(e) || _vault is null) return;
        CopiedToast(SecureClipboard.CopySecret(_vault.RevealPassword(e)), Loc.T("Copied — clears in 20 s", "Kopyalandı — 20 sn sonra silinir"));
        e.LastUsed = DateTimeOffset.UtcNow;
        try { _vault.Save(); } catch { /* ordering is a nicety */ }
    }

    // ── Two-factor codes ───────────────────────────────────────────────────

    private Totp? _totp;
    private DispatcherTimer? _totpTimer;

    /// <summary>Refreshes the live code once a second while a login with 2FA is on screen.</summary>
    private void TickTotp()
    {
        bool live = _vault is not null && _totp is not null && !_editing && TotpRow.Visibility == Visibility.Visible;
        if (!live) { _totpTimer?.Stop(); TotpCode.Text = TotpLeft.Text = ""; return; }
        if (_totpTimer is null)
        {
            _totpTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _totpTimer.Tick += (_, _) => TickTotp();
        }
        _totpTimer.Start();
        var now = DateTimeOffset.UtcNow;
        // A protected login keeps its code hidden like its password; Copy still asks Windows Hello.
        if (_current is { Critical: true }) TotpCode.Text = new string('•', 3) + " " + new string('•', 3);
        else { string c = _totp!.Code(now); TotpCode.Text = c.Length == 6 ? c[..3] + " " + c[3..] : c; }
        int left = _totp!.SecondsLeft(now);
        TotpLeft.Text = Loc.T($"{left} s", $"{left} sn");
        TotpLeft.Foreground = (Brush)FindResource(left <= 5 ? "Caution" : "TextFillColorSecondaryBrush");
        System.Windows.Automation.AutomationProperties.SetName(TotpCode, Loc.T("2FA code", "2FA kodu"));
    }

    private async void OnCopyTotp(object sender, RoutedEventArgs e)
    {
        if (_vault is null || _current is not { } c || _totp is null || !await MayRevealAsync(c) || _vault is null) return;
        CopiedToast(SecureClipboard.CopySecret(_totp.Code(DateTimeOffset.UtcNow)), Loc.T("2FA code copied", "2FA kodu kopyalandı"));
    }

    private void OnCopyUser(object sender, RoutedEventArgs e)
    {
        if (FUser.Text.Length == 0) { ShowToast(Loc.T("This login has no username.", "Bu kayıtta kullanıcı adı yok.")); return; }
        CopiedToast(SecureClipboard.CopySecret(FUser.Text), Loc.T("Username copied", "Kullanıcı adı kopyalandı"));
    }

    // ── Import ─────────────────────────────────────────────────────────────

    private void OnImport(object sender, RoutedEventArgs e)
    {
        if (_vault is null) return;
        var intro = Dialog.Show(this, Loc.T(
            "Import passwords\n\nIn Chrome: chrome://password-manager/settings → Export passwords. Then pick that file.",
            "Parolaları içe aktar\n\nChrome'da: chrome://password-manager/settings → Şifreleri dışa aktar. Sonra o dosyayı seç."),
            "Sesame", MessageBoxButton.OKCancel, MessageBoxImage.Information, MessageBoxResult.OK,
            yes: Loc.T("Choose file", "Dosya seç"));
        if (intro != MessageBoxResult.OK) return;

        var dlg = new OpenFileDialog { Filter = "CSV (*.csv)|*.csv", Title = Loc.T("Pick the exported file", "Dışa aktarılan dosyayı seç") };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var logins = CsvImport.Parse(File.ReadAllText(dlg.FileName));
            var (added, skipped) = CsvImport.AddTo(_vault, logins);
            _vault.Save();
            Analyze();
            string done = Loc.T($"{added} logins imported", $"{added} kayıt aktarıldı") + (skipped > 0 ? Loc.T($" ({skipped} already here)", $" ({skipped} zaten vardı)") : "");
            var shred = Dialog.Show(this, done + "\n\n" + Loc.T(
                "The exported file holds your passwords unencrypted. Delete it now?\nAlso clear the passwords saved in Chrome.",
                "Dışa aktarılan dosyada parolalar şifresiz duruyor. Şimdi silinsin mi?\nChrome'daki kayıtlı parolaları da temizle."),
                "Sesame", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes,
                yes: Loc.T("Delete file", "Dosyayı sil"), no: Loc.T("Keep it", "Kalsın"));
            if (shred == MessageBoxResult.Yes)
            {
                CsvImport.ShredFile(dlg.FileName);
                ShowToast(Loc.T("File deleted", "Dosya silindi"));
            }
        }
        catch (Exception ex) { ShowToast(Loc.T("Import failed: ", "Aktarılamadı: ") + ex.Message, 6, problem: true); }
    }

    // ── Security panel ─────────────────────────────────────────────────────

    private void FillSecurity()
    {
        SecHelloText.Text = !_helloSupported
            ? Loc.T("Not set up. Settings → Accounts → Sign-in options.", "Kurulu değil. Ayarlar → Hesaplar → Oturum açma seçenekleri.")
            : HelloEnabled
                ? Loc.T("On. Open with face, fingerprint or PIN.", "Açık. Yüz, parmak izi ya da PIN ile açılır.")
                : Loc.T("Open with face, fingerprint or PIN — no typing.", "Yüz, parmak izi ya da PIN ile aç — yazmadan.");
        HelloToggle.Content = HelloEnabled ? Loc.T("Turn off", "Kapat") : Loc.T("Turn on", "Aç");
        HelloToggle.IsEnabled = _helloSupported;

        bool paired = _settings.TrustedOrigins.Contains(Pipe.ExtensionOrigin);
        SecExtText.Text = paired
            ? Loc.T("Connected. Fill logins in Chrome with Ctrl+Shift+L.", "Bağlı. Chrome'da Ctrl+Shift+L ile giriş doldur.")
            : Loc.T("Fill logins in Chrome with one click. Takes a minute to add.", "Chrome'da tek tıkla giriş doldur. Eklemek bir dakika sürer.");
        ExtFolder.Content = paired ? Loc.T("Show again", "Tekrar göster") : Loc.T("Add to Chrome", "Chrome'a ekle");
        ExtFolder.Style = (Style)FindResource(paired ? typeof(Button) : "PrimaryButton");
        ExtUnpair.IsEnabled = paired;
        FillRecovery();
        bool usbOn = _settings.UsbBackupId is not null;
        SecUsbText.Text = usbOn
            ? Loc.T("On. Plug in your backup stick and Sesame backs up by itself, quietly.", "Açık. Yedek belleğini taktığında Sesame kendiliğinden, sessizce yedekler.")
            : Loc.T("Pick a USB stick once. Every time you plug it in, Sesame backs up by itself.", "Bir kez USB bellek seç. Her taktığında Sesame kendiliğinden yedekler.");
        UsbPick.Content = usbOn ? Loc.T("Change stick", "Belleği değiştir") : Loc.T("Choose stick", "Bellek seç");
        UsbPick.Style = (Style)FindResource(usbOn ? typeof(Button) : "PrimaryButton");
        UsbOff.Visibility = usbOn ? Visibility.Visible : Visibility.Collapsed;

        bool admin = SystemChecks.DailyAccountIsAdmin();
        int sac = SystemChecks.SmartAppControl();
        var checks = new List<CheckRow>
        {
            new(Loc.T("Sesame is blocked from the internet", "Sesame'in internete çıkışı engelli"),
                Loc.T("Nothing can leave, even by mistake.", "Hiçbir veri dışarı çıkamaz."),
                SystemChecks.FirewallRuleExists(), Loc.T("Add rule", "Kuralı ekle"), () =>
                {
                    if (SystemChecks.AddFirewallRule()) ShowToast(Loc.T("Firewall rule added", "Güvenlik duvarı kuralı eklendi"));
                    else ShowToast(Loc.T("Rule not added.", "Kural eklenmedi."), problem: true);
                }),
            new(Loc.T("Sesame's memory is shut to other apps", "Sesame'in belleği diğer uygulamalara kapalı"),
                Loc.T("Other programs can't read your passwords from it.", "Başka programlar parolalarını buradan okuyamaz."),
                App.Guarded, "", null),
            new(Loc.T("Memory integrity", "Bellek bütünlüğü"),
                Loc.T("Blocks bad drivers.", "Kötü sürücüleri engeller."),
                SystemChecks.MemoryIntegrityOn(), Loc.T("Open setting", "Ayarı aç"), () => SystemChecks.Open("windowsdefender://coreisolation")),
            new(Loc.T("Smart App Control", "Akıllı Uygulama Denetimi"),
                sac == 1 ? Loc.T("On", "Açık") : sac == 2 ? Loc.T("Windows is evaluating.", "Windows değerlendiriyor.")
                         : Loc.T("Blocks untrusted apps.", "Güvenilmeyen uygulamaları engeller."),
                sac == 1, Loc.T("Open setting", "Ayarı aç"), () => SystemChecks.Open("windowsdefender://appbrowser")),
            new(Loc.T("Standard everyday account", "Günlük hesap standart"),
                admin ? Loc.T("You're an admin. A standard account stops most malware.", "Yönetici hesabındasın. Standart hesap çoğu zararlıyı durdurur.")
                      : Loc.T("Good.", "İyi."),
                !admin, Loc.T("Manage accounts", "Hesapları yönet"), () => SystemChecks.Open("ms-settings:otherusers")),
            new(Loc.T("Recovery code", "Kurtarma kodu"),
                Loc.T("Gets you back in if you forget your password.", "Parolanı unutursan seni geri sokar."),
                File.Exists(RecoveryPath), Loc.T("Create code", "Kod oluştur"), () => OnRecMake(this, new RoutedEventArgs())),
            new(Loc.T("Recent backup", "Güncel yedek"),
                _settings.LastBackup is { } b ? Loc.T($"Last: {b.LocalDateTime:d}", $"Son: {b.LocalDateTime:d}") : Loc.T("None yet.", "Henüz yok."),
                _settings.LastBackup is { } lb && DateTimeOffset.UtcNow - lb < TimeSpan.FromDays(30), Loc.T("Back up", "Yedekle"), () => OnBackup(this, new RoutedEventArgs())),
        };
        Checks.ItemsSource = checks;
    }

    private void OnCheckFix(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is CheckRow c) { c.Fix?.Invoke(); Dispatcher.BeginInvoke(FillSecurity, DispatcherPriority.Background); }
    }

    private async void OnHelloToggle(object sender, RoutedEventArgs e)
    {
        if (_vault is null) return;
        HelloToggle.IsEnabled = false;
        try
        {
            if (HelloEnabled) { await Hello.DisableAsync(Dir); ShowToast(Loc.T("Windows Hello turned off", "Windows Hello kapatıldı")); }
            else if (await Hello.EnableAsync(_vault, Dir)) ShowToast(Loc.T("Windows Hello is on", "Windows Hello açıldı"));
            else ShowToast(Loc.T("Hello not turned on.", "Hello açılmadı."), problem: true);
        }
        catch (Exception ex) { ShowToast(ex.Message, 5, problem: true); }
        FillSecurity();
    }

    private void OnFamily(object sender, RoutedEventArgs e) => SystemChecks.Open("https://malthen.dev/projectdetail/kestrel");

    private void OnExtFolder(object sender, RoutedEventArgs e) => GuideExtension();

    /// <summary>
    /// Chrome only lets an app add an extension silently when it comes from the Web Store, so we walk the user
    /// through "Load unpacked": open the extensions page, show the folder, copy its path, say the three steps.
    /// </summary>
    internal void GuideExtension()
    {
        try
        {
            ExtensionFiles.Extract(ExtensionDir);
            try { Clipboard.SetText(ExtensionDir); } catch { /* clipboard busy: the steps still show the path */ }
            bool chrome = SystemChecks.OpenChromeExtensions();
            System.Diagnostics.Process.Start("explorer.exe", $"\"{ExtensionDir}\"");
            Dialog.Show(this, Loc.T(
                $"Add Sesame to Chrome\n\n1. Turn on Developer mode (top right of the page that just opened).\n2. Choose \"Load unpacked\".\n3. Paste the folder path (already copied) and choose Select folder.\n\nFolder: {ExtensionDir}\n\nThe first time you use it, Sesame asks you to confirm the connection.",
                $"Sesame'i Chrome'a ekle\n\n1. Az önce açılan sayfanın sağ üstünden Geliştirici modunu aç.\n2. \"Paketlenmemiş öğe yükle\"yi seç.\n3. Klasör yolunu yapıştır (zaten kopyalandı) ve Klasör seç'e bas.\n\nKlasör: {ExtensionDir}\n\nİlk kullanımda Sesame bağlantıyı onaylamanı ister.")
                + (chrome ? "" : Loc.T("\n\nChrome wasn't found. Open chrome://extensions in Chrome yourself.", "\n\nChrome bulunamadı. chrome://extensions sayfasını Chrome'da kendin aç.")),
                "Sesame", MessageBoxButton.OK, MessageBoxImage.Information, yes: Loc.T("Got it", "Anladım"));
        }
        catch (Exception ex) { ShowToast(Loc.T("Couldn't prepare the extension: ", "Eklenti hazırlanamadı: ") + ex.Message, problem: true); }
    }

    private void OnExtUnpair(object sender, RoutedEventArgs e)
    {
        _settings.TrustedOrigins.Clear();
        _settings.Save(Dir);
        FillSecurity();
        ShowToast(Loc.T("Extension disconnected", "Eklenti bağlantısı kaldırıldı"));
    }

    private async void OnChangePwd(object sender, RoutedEventArgs e)
    {
        if (_vault is null) return;
        string cur = CurPwd.Password, n1 = NewPwd1.Password, n2 = NewPwd2.Password;
        if (n1 != n2) { ShowToast(Loc.T("Passwords don't match.", "Parolalar aynı değil."), problem: true); return; }
        if (n1.Length < 12) { ShowToast(Loc.T("At least 12 characters.", "En az 12 karakter."), problem: true); return; }
        ChangePwd.IsEnabled = false;
        var vault = _vault;
        try
        {
            await Task.Run(() =>
            {
                byte[] key = KeyFile.Read(KeyPath);
                Vault.Open(VaultPath, cur, key).Dispose(); // proves the current password
                vault.ChangeCredentials(n1, key);
            });
            CurPwd.Clear(); NewPwd1.Clear(); NewPwd2.Clear();
            TrimMemory();
            _settings.LastPasswordUnlock = DateTimeOffset.UtcNow;
            _settings.Save(Dir);
            ShowToast(Loc.T("Password changed", "Parola değişti"));
        }
        catch (WrongCredentialsException) { ShowToast(Loc.T("Current password is wrong.", "Şu anki parola yanlış."), problem: true); }
        catch (Exception ex) { ShowToast(ex.Message, 5, problem: true); }
        finally { ChangePwd.IsEnabled = true; }
    }

    // ── Backup ─────────────────────────────────────────────────────────────

    private void OnBackup(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = Loc.T("Choose a backup folder (USB is best)", "Yedek klasörü seç (USB en iyisi)") };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            BackupTo(dlg.FolderName);
            ShowToast(Loc.T("Backed up. Keep it safe.", "Yedeklendi. Güvenli yerde sakla."), 4);
        }
        catch (Exception ex) { ShowToast(Loc.T("Backup failed: ", "Yedeklenemedi: ") + ex.Message, 5, problem: true); }
    }

    /// <summary>Copies the encrypted files only; nothing is ever decrypted for a backup.</summary>
    private void BackupTo(string folder)
    {
        string target = Path.Combine(folder, $"Sesame {DateTime.Now:yyyy-MM-dd}");
        Directory.CreateDirectory(target);
        File.Copy(VaultPath, Path.Combine(target, "vault.sesame"), overwrite: true);
        File.Copy(KeyPath, Path.Combine(target, "vault.skey"), overwrite: true);
        if (File.Exists(RecoveryPath)) File.Copy(RecoveryPath, Path.Combine(target, "vault.recovery"), overwrite: true);
        _settings.LastBackup = DateTimeOffset.UtcNow;
        _settings.Save(Dir);
        if (_vault is not null) { Analyze(); FillPills(); }
    }

    // ── Automatic USB backup ───────────────────────────────────────────────

    private const string UsbMarker = "Sesame backup.id", UsbFolder = "Sesame backups";
    private const int UsbKeep = 10;
    private readonly DispatcherTimer _usb = new() { Interval = TimeSpan.FromSeconds(20) };

    private void OnUsbPick(object sender, RoutedEventArgs e)
    {
        var drives = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Removable && d.IsReady).ToList();
        if (drives.Count == 0) { ShowToast(Loc.T("Plug in a USB stick first.", "Önce bir USB bellek tak."), problem: true); return; }
        var d = drives[0];
        if (drives.Count > 1)
        {
            var dlg = new OpenFolderDialog { Title = Loc.T("Choose the USB stick", "USB belleği seç"), InitialDirectory = d.RootDirectory.FullName };
            if (dlg.ShowDialog(this) != true) return;
            d = drives.FirstOrDefault(x => string.Equals(x.RootDirectory.FullName, Path.GetPathRoot(dlg.FolderName), StringComparison.OrdinalIgnoreCase))!;
            if (d is null) { ShowToast(Loc.T("That isn't a USB stick.", "Bu bir USB bellek değil."), problem: true); return; }
        }
        try
        {
            string id = Guid.NewGuid().ToString("N");
            File.WriteAllText(Path.Combine(d.RootDirectory.FullName, UsbMarker), id);
            _settings.UsbBackupId = id;
            BackupTo(Path.Combine(d.RootDirectory.FullName, UsbFolder));
            FillSecurity();
            string name = d.VolumeLabel is { Length: > 0 } l ? $"{l} ({d.Name.TrimEnd('\\')})" : d.Name.TrimEnd('\\');
            ShowToast(Loc.T($"Backed up to {name}. It will back up by itself from now on.", $"{name} belleğine yedeklendi. Bundan sonra kendiliğinden yedekler."), 6);
        }
        catch (Exception ex) { ShowToast(Loc.T("Backup failed: ", "Yedeklenemedi: ") + ex.Message, 5, problem: true); }
    }

    private void OnUsbOff(object sender, RoutedEventArgs e)
    {
        _settings.UsbBackupId = null;
        _settings.Save(Dir);
        FillSecurity();
    }

    /// <summary>When the chosen stick is in and the vault changed since the last backup, back up quietly.</summary>
    private void UsbTick()
    {
        if (_settings.UsbBackupId is not { } id || !File.Exists(VaultPath)) return;
        try
        {
            var stick = DriveInfo.GetDrives().FirstOrDefault(d => d.DriveType == DriveType.Removable && d.IsReady
                && File.Exists(Path.Combine(d.RootDirectory.FullName, UsbMarker))
                && File.ReadAllText(Path.Combine(d.RootDirectory.FullName, UsbMarker)).Trim() == id);
            if (stick is null) return;
            if (_settings.LastBackup is { } last && File.GetLastWriteTimeUtc(VaultPath) <= last.UtcDateTime) return;
            string root = Path.Combine(stick.RootDirectory.FullName, UsbFolder);
            BackupTo(root);
            // Keep the newest few days; older copies only take space.
            foreach (var old in new DirectoryInfo(root).GetDirectories("Sesame *").OrderByDescending(x => x.Name).Skip(UsbKeep))
                old.Delete(recursive: true);
            if (IsVisible) ShowToast(Loc.T("Backed up to your USB stick", "USB belleğe yedeklendi"), 4);
            else _tray?.Notify(Loc.T("Backed up to your USB stick", "USB belleğe yedeklendi"));
        }
        catch { /* a stick pulled out mid-copy just waits for next time */ }
    }

    // ── Browser bridge (IBridgeHost) ───────────────────────────────────────

    Vault? IBridgeHost.Vault => _vault;

    public void ShowWindow() => BringToFront();

    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
        Topmost = true; Topmost = false; // Windows only lets the foreground app take focus; this nudges it
        if (_vault is null) Master.Focus(); else { Search.Focus(); Search.SelectAll(); }
    }

    public Task<bool> ConfirmCriticalAsync(Entry e) =>
        Hello.ConfirmAsync(Hwnd, Loc.T($"Sesame: fill {e.Title} in Chrome", $"Sesame: {e.Title} Chrome'da doldurulsun"));

    public Task<bool> ConfirmSaveAsync(string host, string username, bool update)
    {
        BringToFront();
        string who = username.Length > 0 ? $" ({username})" : "";
        bool yes = Dialog.Show(this,
            update ? Loc.T($"Update password for {host}{who}?", $"{host}{who} parolası güncellensin mi?")
                   : Loc.T($"Save login for {host}{who}?", $"{host}{who} kaydedilsin mi?"),
            "Sesame", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes,
            yes: update ? Loc.T("Update", "Güncelle") : Loc.T("Save", "Kaydet"), no: Loc.T("Don't save", "Kaydetme")) == MessageBoxResult.Yes;
        return Task.FromResult(yes);
    }

    public void VaultChanged() { Analyze(); ShowToast(Loc.T("Saved from Chrome", "Chrome'dan kaydedildi")); }

    /// <summary>First contact from the extension: the user confirms once.</summary>
    private Task<bool> TrustOriginAsync(string origin) => Dispatcher.InvokeAsync(() =>
    {
        if (_settings.TrustedOrigins.Contains(origin)) return true;
        BringToFront();
        bool yes = Dialog.Show(this, Loc.T(
            "Connect the Chrome extension?\n\nOnly say yes if you just added it.",
            "Chrome eklentisi bağlansın mı?\n\nYalnızca az önce sen eklediysen evet de."),
            "Sesame", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No,
            yes: Loc.T("Connect", "Bağla"), no: Loc.T("Don't connect", "Bağlama")) == MessageBoxResult.Yes;
        if (yes) { _settings.TrustedOrigins.Add(origin); _settings.Save(Dir); }
        return yes;
    }).Task;

    // ── Helpers ────────────────────────────────────────────────────────────

    /// <summary>The big copy button says "Copied" for a moment, then returns.</summary>
    private void FlashCopied()
    {
        if (!BigCopyPwd.IsVisible) return;
        BigCopyPwdLabel.Text = Loc.T("Copied", "Kopyalandı");
        Motion.FadeUp(BigCopyPwd, 0, 3, 180);
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.4) };
        t.Tick += (_, _) => { t.Stop(); BigCopyPwdLabel.Text = CopyMainLabel(); };
        t.Start();
    }

    private void OnToastClose(object sender, RoutedEventArgs e) { _toastTimer.Stop(); _toastAction = null; Toast.Visibility = Visibility.Collapsed; }

    private void CopiedToast(bool ok, string done)
    {
        if (ok) { ShowToast(done); FlashCopied(); }
        else ShowToast(Loc.T("Clipboard busy. Try again.", "Pano meşgul. Tekrar dene."), 3, problem: true);
    }

    private Action? _toastAction;

    private void OnToastAction(object sender, RoutedEventArgs e)
    {
        var a = _toastAction;
        OnToastClose(sender, e);
        a?.Invoke();
    }

    private void ShowToast(string text, double seconds = 2.5, bool problem = false, (string Label, Action Run)? action = null)
    {
        ToastText.Text = text;
        _toastAction = action?.Run;
        ToastAction.Content = action?.Label;
        ToastAction.Visibility = action is null ? Visibility.Collapsed : Visibility.Visible;
        ToastIcon.Text = problem ? "" : "";
        ToastIcon.SetResourceReference(TextBlock.ForegroundProperty, problem ? "Caution" : "Accent");
        Toast.Visibility = Visibility.Visible;
        ToastClose.Visibility = problem ? Visibility.Visible : Visibility.Collapsed;
        System.Windows.Automation.AutomationProperties.SetLiveSetting(ToastText,
            problem ? System.Windows.Automation.AutomationLiveSetting.Assertive : System.Windows.Automation.AutomationLiveSetting.Polite);
        System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(ToastText)?
            .RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
        _toastTimer.Stop();
        if (problem) return; // stays until closed
        _toastTimer.Interval = TimeSpan.FromSeconds(seconds);
        _toastTimer.Start();
    }

    private static TimeSpan Idle()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref info) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.dwTime)) : TimeSpan.Zero;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotKey && wParam.ToInt32() == HotKeyId)
        {
            // Second press hides Sesame at once, e.g. when someone walks up.
            if (IsActive && IsVisible && WindowState != WindowState.Minimized) Hide(); else BringToFront();
            handled = true;
        }
        return IntPtr.Zero;
    }

    private const int WmHotKey = 0x0312, HotKeyId = 0xB570;
    private const uint ModAlt = 0x1, ModControl = 0x2, ModNoRepeat = 0x4000;
    private const uint WdaExcludeFromCapture = 0x11;
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint affinity);
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [StructLayout(LayoutKind.Sequential)] private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

    private sealed class Row(Entry e, Issue issue)
    {
        public Entry Entry { get; } = e;
        public string Title => Entry.Title;
        public string Subtitle => Entry.Kind == EntryKind.Login
            ? (Entry.Username.Length > 0 ? Entry.Username : Entry.Url)
            : KindName(Entry.Kind) + (Entry.Username.Length > 0 ? " · " + Entry.Username : "");
        public string Initial => Entry.Title.Length > 0 ? char.ToUpper(Entry.Title[0]).ToString() : "•";
        public Visibility FavoriteVisibility => Entry.Favorite ? Visibility.Visible : Visibility.Collapsed;
        public string FixLabel => Loc.T("Fix", "Düzelt");
        public string RestoreLabel => Loc.T("Restore", "Geri getir");
        public string PurgeLabel => Loc.T("Delete for good", "Kalıcı olarak sil");
        public string DeletedText => Entry.Deleted is { } d
            ? Loc.T($"Deleted {d.LocalDateTime:d} · goes for good in {Math.Max(0, 30 - (int)(DateTimeOffset.UtcNow - d).TotalDays)} days",
                    $"{d.LocalDateTime:d} tarihinde silindi · {Math.Max(0, 30 - (int)(DateTimeOffset.UtcNow - d).TotalDays)} gün sonra kalıcı olarak silinir")
            : "";
        // Screen readers read list items through ToString.
        public override string ToString() => string.Join(", ", new[] { Title, Subtitle, IssueSentence(issue, hint: false), Entry.Favorite ? Loc.T("favourite", "sık kullanılan") : "" }.Where(x => x.Length > 0));

        // A calm, steady colour per site (from its name), so logins are easy to tell apart at a glance.
        private static readonly double[] Hues = [174, 200, 222, 262, 320, 350, 18, 36, 140, 96];
        private double Hue => Hues[(int)((uint)StableHash(OriginMatch.Host(Entry.Url) ?? Entry.Title) % (uint)Hues.Length)];
        public Brush TileBrush => new SolidColorBrush(Hsl(Hue, 0.45, 0.5, 0x33));
        public Brush SolidBrush => new LinearGradientBrush(Hsl(Hue, 0.5, 0.52, 0xFF), Hsl(Hue, 0.55, 0.36, 0xFF), 60);
        public Color Wash(byte alpha) => Hsl(Hue, 0.5, 0.45, alpha);
        public Brush InitialBrush => new SolidColorBrush(Hsl(Hue, 0.55, App.IsLight ? 0.32 : 0.72, 0xFF));

        private static int StableHash(string s) { unchecked { int h = 23; foreach (char c in s.ToLowerInvariant()) h = h * 31 + c; return h; } }

        private static Color Hsl(double h, double s, double l, byte a)
        {
            double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
            var (r, g, b) = h < 60 ? (c, x, 0d) : h < 120 ? (x, c, 0d) : h < 180 ? (0d, c, x) : h < 240 ? (0d, x, c) : h < 300 ? (x, 0d, c) : (c, 0d, x);
            return Color.FromArgb(a, (byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
        }
        public Visibility IssueVisibility => issue == Issue.None ? Visibility.Collapsed : Visibility.Visible;
        public string IssueText => IssueSentence(issue, hint: false);
    }

    private sealed class NavRow(string key, string glyph, string label, string status, bool alert = false, string? shortLabel = null)
    {
        public string Key { get; } = key;
        public string Glyph { get; } = glyph;
        public string Label { get; } = label;
        public string Short { get; } = shortLabel ?? label;
        public string Status { get; } = status;
        public string Tip => Status.Length > 0 ? $"{Label}  {Status}" : Label;
        public Visibility AlertVisibility => alert ? Visibility.Visible : Visibility.Collapsed;
        public override string ToString() => Status.Length > 0 ? $"{Label}, {Status}" : Label;
    }

    private sealed class CheckRow(string title, string detail, bool ok, string? fixLabel = null, Action? fix = null)
    {
        public string Title { get; } = title;
        public string Detail { get; } = detail;
        public string Glyph => ok ? "" : "";
        public Brush Brush => (Brush)Application.Current.Resources[ok ? "Success" : "Caution"];
        public string? FixLabel { get; } = fixLabel;
        public Action? Fix { get; } = fix;
        public Visibility FixVisibility => !ok && Fix is not null ? Visibility.Visible : Visibility.Collapsed;
    }
}
