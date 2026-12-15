using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Bastion.Core.Crypto;
using Bastion.Core.Tools;
using Bastion.Core.Vault;
using Microsoft.Win32;

namespace Bastion;

public partial class MainWindow : Window
{
    // BASTION_DIR lets tests run against a throwaway vault.
    private static readonly string Dir = Environment.GetEnvironmentVariable("BASTION_DIR") is { Length: > 0 } d ? d
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Bastion");
    private static readonly string VaultPath = Path.Combine(Dir, "vault.bastion");
    private static readonly string KeyPath = Path.Combine(Dir, "vault.bkey");
    private static readonly TimeSpan IdleLock = TimeSpan.FromMinutes(5);

    private Vault? _vault;
    private Entry? _current;
    private bool _isNew, _pwdDirty, _syncingPwd;
    private readonly DispatcherTimer _idle = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(2.5) };

    private bool FirstRun => !File.Exists(VaultPath);

    public MainWindow()
    {
        InitializeComponent();
        ApplyText();
        ShowLock();

        _idle.Tick += (_, _) => { if (_vault is not null && Idle() > IdleLock) Lock(); };
        _idle.Start();
        _toastTimer.Tick += (_, _) => { Toast.Visibility = Visibility.Collapsed; _toastTimer.Stop(); };
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerMode;
        // Hidden from screenshots and recordings; QA runs against a throwaway vault may opt out to check the design.
        if (Environment.GetEnvironmentVariable("BASTION_QA_CAPTURE") != "1" || Environment.GetEnvironmentVariable("BASTION_DIR") is null)
            SourceInitialized += (_, _) => SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, WdaExcludeFromCapture);
        Loaded += (_, _) => Master.Focus();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerMode;
        Lock();
        SecureClipboard.ClearNow();
        base.OnClosing(e);
    }

    // ── Text ───────────────────────────────────────────────────────────────

    private void ApplyText()
    {
        SearchHint.Text = Loc.T("Search sites and usernames", "Site veya kullanıcı adı ara");
        BackupLabel.Text = Loc.T("Back up", "Yedekle");
        LockLabel.Text = Loc.T("Lock", "Kilitle");
        NewLabel.Text = Loc.T("New", "Yeni");
        LTitle.Text = Loc.T("Name", "Ad");
        LUrl.Text = Loc.T("Website", "Web sitesi");
        LUser.Text = Loc.T("Username or email", "Kullanıcı adı veya e-posta");
        LPwd.Text = Loc.T("Password", "Parola");
        LNotes.Text = Loc.T("Notes", "Notlar");
        FFav.Content = Loc.T("Favourite", "Sık kullanılan");
        SaveButton.Content = Loc.T("Save", "Kaydet");
        DeleteButton.Content = Loc.T("Delete", "Sil");
        NoSelectionText.Text = Loc.T("Pick a login on the left, or add a new one.", "Soldan bir kayıt seç ya da yenisini ekle.");
        System.Windows.Controls.ToolTipService.SetToolTip(CopyUser, Loc.T("Copy username", "Kullanıcı adını kopyala"));
        System.Windows.Controls.ToolTipService.SetToolTip(CopyPwd, Loc.T("Copy password (cleared in 20 s)", "Parolayı kopyala (20 sn sonra silinir)"));
        System.Windows.Controls.ToolTipService.SetToolTip(ShowPwd, Loc.T("Show or hide", "Göster / gizle"));
        System.Windows.Controls.ToolTipService.SetToolTip(GenPwd, Loc.T("Generate a strong password", "Güçlü parola üret"));
        foreach (var (b, n) in new[] { (CopyUser, "Copy username"), (CopyPwd, "Copy password"), (ShowPwd, "Show password"), (GenPwd, "Generate password") })
            System.Windows.Automation.AutomationProperties.SetName(b, n);
    }

    // ── Lock screen ────────────────────────────────────────────────────────

    private void ShowLock()
    {
        bool first = FirstRun;
        LockTitle.Text = first ? Loc.T("Create your vault", "Kasanı oluştur") : Loc.T("Bastion is locked", "Bastion kilitli");
        LockHint.Text = first
            ? Loc.T("Choose a long master password: four or more unrelated words work well. It never leaves this PC and can't be recovered.",
                    "Uzun bir ana parola seç: birbiriyle ilgisiz dört-beş kelime iyi çalışır. Bu bilgisayardan hiç çıkmaz ve kurtarılamaz.")
            : Loc.T("Enter your master password.", "Ana parolanı yaz.");
        PwdLabel.Text = Loc.T("Master password", "Ana parola");
        ConfirmLabel.Text = Loc.T("Type it again", "Tekrar yaz");
        ConfirmRow.Visibility = first ? Visibility.Visible : Visibility.Collapsed;
        UnlockButton.Content = first ? Loc.T("Create vault", "Kasayı oluştur") : Loc.T("Unlock", "Kilidi aç");
        LockError.Visibility = Visibility.Collapsed;
        Working.Visibility = Visibility.Collapsed;
        UnlockButton.IsEnabled = true;
        LockView.Visibility = Visibility.Visible;
        VaultView.Visibility = SearchHost.Visibility = TitleActions.Visibility = Visibility.Collapsed;
        Master.Focus();
    }

    private void OnMasterKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) OnUnlock(sender, e); }

    private async void OnUnlock(object sender, RoutedEventArgs e)
    {
        string pwd = Master.Password;
        bool first = FirstRun;
        if (pwd.Length == 0) { Fail(Loc.T("Type your master password.", "Ana parolanı yaz.")); return; }
        if (first)
        {
            if (pwd != Confirm.Password) { Fail(Loc.T("The two passwords don't match.", "İki parola aynı değil.")); return; }
            if (pwd.Length < 12) { Fail(Loc.T("Use at least 12 characters - a few words is easiest.", "En az 12 karakter kullan; birkaç kelime en kolayı.")); return; }
        }

        UnlockButton.IsEnabled = false;
        LockError.Visibility = Visibility.Collapsed;
        Working.Text = first ? Loc.T("Creating your vault…", "Kasan oluşturuluyor…") : Loc.T("Unlocking…", "Kilit açılıyor…");
        Working.Visibility = Visibility.Visible;
        try
        {
            _vault = await Task.Run(() =>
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
            ShowVault();
            if (first) ShowToast(Loc.T("Vault created. Use Back up to keep a copy on a USB stick.", "Kasa oluşturuldu. Yedekle ile USB belleğe bir kopya al."), 6);
        }
        catch (WrongCredentialsException) { Fail(Loc.T("That password isn't right.", "Parola doğru değil.")); Master.SelectAll(); }
        catch (FileNotFoundException) { Fail(Loc.T("The key file (vault.bkey) is missing. Copy it back from your backup into ", "Anahtar dosyası (vault.bkey) bulunamadı. Yedeğinden şuraya geri kopyala: ") + Dir); }
        catch (Exception ex) { Fail(ex.Message); }
        finally { UnlockButton.IsEnabled = true; Working.Visibility = Visibility.Collapsed; }
    }

    private void Fail(string text) { LockError.Text = text; LockError.Visibility = Visibility.Visible; }

    private void Lock()
    {
        if (_vault is null) return;
        _vault.Dispose();
        _vault = null;
        _current = null;
        List.ItemsSource = null;
        ClearDetail();
        Search.Clear();
        ShowLock();
    }

    private void OnLock(object sender, RoutedEventArgs e) => Lock();
    private void OnLockCmd(object sender, ExecutedRoutedEventArgs e) => Lock();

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

    private void ShowVault()
    {
        LockView.Visibility = Visibility.Collapsed;
        VaultView.Visibility = SearchHost.Visibility = TitleActions.Visibility = Visibility.Visible;
        Refresh();
        Search.Focus();
    }

    private void Refresh(Entry? select = null)
    {
        if (_vault is null) return;
        string q = Search.Text.Trim();
        var rows = _vault.Entries
            .Where(e => q.Length == 0 || e.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                     || e.Url.Contains(q, StringComparison.OrdinalIgnoreCase) || e.Username.Contains(q, StringComparison.CurrentCultureIgnoreCase))
            .OrderByDescending(e => e.Favorite).ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(e => new Row(e)).ToList();
        List.ItemsSource = rows;
        SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        CountText.Text = Loc.T($"{_vault.Entries.Count} logins", $"{_vault.Entries.Count} kayıt");
        EmptyText.Text = _vault.Entries.Count == 0
            ? Loc.T("No logins yet. Add one with New (Ctrl+N).", "Henüz kayıt yok. Yeni (Ctrl+N) ile ekle.")
            : Loc.T("Nothing matches.", "Eşleşen kayıt yok.");
        EmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (select is not null) List.SelectedItem = rows.FirstOrDefault(r => r.Entry == select);
    }

    private void OnSearch(object sender, System.Windows.Controls.TextChangedEventArgs e) => Refresh(_current);

    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down && List.Items.Count > 0) { List.SelectedIndex = 0; (List.ItemContainerGenerator.ContainerFromIndex(0) as UIElement)?.Focus(); e.Handled = true; }
        else if (e.Key == Key.Enter && List.Items.Count > 0) { List.SelectedIndex = 0; CopyPassword(((Row)List.Items[0]).Entry); e.Handled = true; }
        else if (e.Key == Key.Escape) Search.Clear();
    }

    private void OnListKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && List.SelectedItem is Row r) { CopyPassword(r.Entry); e.Handled = true; }
    }

    private void OnFindCmd(object sender, ExecutedRoutedEventArgs e) { if (_vault is not null) { Search.Focus(); Search.SelectAll(); } }

    private void OnSelect(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (List.SelectedItem is Row r) Edit(r.Entry, isNew: false);
    }

    private void OnNew(object sender, RoutedEventArgs e)
    {
        if (_vault is null) return;
        List.SelectedItem = null;
        Edit(new Entry(), isNew: true);
        SetPassword(PasswordGenerator.Generate());
        FTitle.Focus();
    }

    private void Edit(Entry e, bool isNew)
    {
        _current = e;
        _isNew = isNew;
        DetailHeading.Text = isNew ? Loc.T("New login", "Yeni kayıt") : e.Title;
        FTitle.Text = e.Title;
        FUrl.Text = e.Url;
        FUser.Text = e.Username;
        FFav.IsChecked = e.Favorite;
        // The password stays sealed until it is shown or copied.
        SetPassword("");
        _pwdDirty = false;
        FNotes.Text = isNew || _vault is null ? "" : _vault.RevealNotes(e);
        PwdMeta.Text = isNew ? "" : Loc.T($"Last changed {e.PasswordChanged.LocalDateTime:d}", $"Son değişiklik {e.PasswordChanged.LocalDateTime:d}");
        ShowPlain(false);
        DeleteButton.Visibility = isNew ? Visibility.Collapsed : Visibility.Visible;
        Detail.Visibility = Visibility.Visible;
        NoSelection.Visibility = Visibility.Collapsed;
    }

    private void ClearDetail()
    {
        FTitle.Clear(); FUrl.Clear(); FUser.Clear(); FNotes.Clear(); SetPassword(""); ShowPlain(false);
        Detail.Visibility = Visibility.Collapsed;
        NoSelection.Visibility = Visibility.Visible;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (_vault is null || _current is null) return;
        if (FTitle.Text.Trim().Length == 0 && FUrl.Text.Trim().Length == 0)
        {
            ShowToast(Loc.T("Give it a name or a website.", "Bir ad ya da web sitesi yaz."), problem: true);
            FTitle.Focus();
            return;
        }
        var entry = _current;
        entry.Title = FTitle.Text.Trim().Length > 0 ? FTitle.Text.Trim() : HostOf(FUrl.Text);
        entry.Url = FUrl.Text.Trim();
        entry.Username = FUser.Text.Trim();
        entry.Favorite = FFav.IsChecked == true;
        string? pwd = _pwdDirty ? CurrentPasswordText() : null;
        if (_isNew) _vault.Add(entry, pwd ?? "", FNotes.Text);
        else _vault.Update(entry, pwd, FNotes.Text);
        try { _vault.Save(); }
        catch (Exception ex) { ShowToast(Loc.T("Couldn't save: ", "Kaydedilemedi: ") + ex.Message, 5, problem: true); return; }
        _isNew = false;
        Refresh(entry);
        ShowToast(Loc.T("Saved", "Kaydedildi"));
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        if (_vault is null || _current is null || _isNew) return;
        var answer = MessageBox.Show(this,
            Loc.T($"Delete \"{_current.Title}\"?\n\nThis can't be undone.", $"\"{_current.Title}\" silinsin mi?\n\nBu geri alınamaz."),
            "Bastion", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        _vault.Remove(_current);
        _vault.Save();
        _current = null;
        ClearDetail();
        Refresh();
        ShowToast(Loc.T("Deleted", "Silindi"));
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
    }

    /// <summary>Opens the sealed password into the field, once, when the user needs it.</summary>
    private void EnsureRevealed()
    {
        if (_pwdDirty || _isNew || _vault is null || _current is null) return;
        SetPassword(_vault.RevealPassword(_current));
        _pwdDirty = false;
    }

    private void OnPwdChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingPwd) return;
        _syncingPwd = true; FPwdPlain.Text = FPwd.Password; _syncingPwd = false;
        _pwdDirty = true;
    }

    private void OnPwdPlainChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_syncingPwd) return;
        _syncingPwd = true; FPwd.Password = FPwdPlain.Text; _syncingPwd = false;
        _pwdDirty = true;
    }

    private void OnShowPwd(object sender, RoutedEventArgs e)
    {
        bool show = FPwdPlain.Visibility != Visibility.Visible;
        if (show) EnsureRevealed();
        ShowPlain(show);
    }

    private void ShowPlain(bool show)
    {
        FPwdPlain.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        FPwd.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        ShowIcon.Text = show ? "" : "";
    }

    private void OnGenerate(object sender, RoutedEventArgs e)
    {
        SetPassword(PasswordGenerator.Generate());
        ShowPlain(true);
        ShowToast(Loc.T("New password made - Save to keep it", "Yeni parola üretildi; saklamak için Kaydet"));
    }

    private void OnCopyPwd(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;
        if (_pwdDirty || _isNew) { CopiedToast(SecureClipboard.CopySecret(CurrentPasswordText()), Loc.T("Password copied - cleared in 20 s", "Parola kopyalandı; 20 sn sonra silinecek")); }
        else CopyPassword(_current);
    }

    private void CopyPassword(Entry e)
    {
        if (_vault is null) return;
        CopiedToast(SecureClipboard.CopySecret(_vault.RevealPassword(e)), Loc.T("Password copied - cleared in 20 s", "Parola kopyalandı; 20 sn sonra silinecek"));
    }

    private void OnCopyUser(object sender, RoutedEventArgs e)
    {
        if (FUser.Text.Length == 0) return;
        CopiedToast(SecureClipboard.CopySecret(FUser.Text), Loc.T("Username copied", "Kullanıcı adı kopyalandı"));
    }

    // ── Backup ─────────────────────────────────────────────────────────────

    private void OnBackup(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = Loc.T("Choose a folder for the backup (a USB stick is best)", "Yedek için klasör seç (en iyisi USB bellek)") };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            string stamp = DateTime.Now.ToString("yyyy-MM-dd");
            string target = Path.Combine(dlg.FolderName, $"Bastion {stamp}");
            Directory.CreateDirectory(target);
            File.Copy(VaultPath, Path.Combine(target, "vault.bastion"), overwrite: true);
            File.Copy(KeyPath, Path.Combine(target, "vault.bkey"), overwrite: true);
            ShowToast(Loc.T("Backed up. Keep it somewhere safe - with your password it opens the vault.", "Yedeklendi. Güvenli bir yerde sakla; parolanla birlikte kasayı açar."), 6);
        }
        catch (Exception ex) { ShowToast(Loc.T("Backup failed: ", "Yedekleme olmadı: ") + ex.Message, 5, problem: true); }
    }

    private void CopiedToast(bool ok, string done)
    {
        if (ok) ShowToast(done);
        else ShowToast(Loc.T("The clipboard is busy - try again", "Pano meşgul; tekrar dene"), 3, problem: true);
    }

    // ── Helpers ────────────────────────────────────────────────────────────

    private void ShowToast(string text, double seconds = 2.5, bool problem = false)
    {
        ToastText.Text = text;
        ToastIcon.Text = problem ? "\uE7BA" : "\uE73E";
        ToastIcon.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, problem ? "Caution" : "Accent");
        Toast.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromSeconds(seconds);
        _toastTimer.Start();
    }

    private static string HostOf(string url) =>
        Uri.TryCreate(url.Contains("://") ? url : "https://" + url, UriKind.Absolute, out var u) ? u.Host.Replace("www.", "") : url;

    private static TimeSpan Idle()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref info) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.dwTime)) : TimeSpan.Zero;
    }

    private const uint WdaExcludeFromCapture = 0x11;
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint affinity);
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
    [StructLayout(LayoutKind.Sequential)] private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

    private sealed class Row(Entry e)
    {
        public Entry Entry { get; } = e;
        public string Title => Entry.Title;
        public string Subtitle => Entry.Username.Length > 0 ? Entry.Username : Entry.Url;
        public string Initial => Entry.Title.Length > 0 ? char.ToUpperInvariant(Entry.Title[0]).ToString() : "•";
        public Visibility FavoriteVisibility => Entry.Favorite ? Visibility.Visible : Visibility.Collapsed;
    }
}
