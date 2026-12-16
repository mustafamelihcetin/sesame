# Sesame

A password vault that never goes online.

Sesame keeps all your logins in one encrypted file on your PC. No account, no cloud, no sync
server, no telemetry: the app has no network code at all, and it can add a Windows Firewall rule
that blocks it from the internet entirely.

* **Vault**: one encrypted file. AES-256-GCM, Argon2id (1 GiB), and a separate 256-bit key file,
  so a stolen vault can't be brute-forced on the password alone. Every entry has its own key.
* **Windows Hello**: open with your face, fingerprint or PIN. The key sits in the PC's security
  chip (TPM) and can't be copied. Once a week Sesame still asks for the master password.
* **Key accounts**: mark email, bank and the like so they need Windows Hello every time.
* **Chrome / Edge extension**: fills only when you click, only on the matching site (HTTPS, exact
  domain or its subdomains), only in the top frame. It has no internet access and talks only to
  Sesame on the same PC (native messaging).
* **Health**: weak, reused and year-old passwords, worked out on your PC.
* **Import**: from Chrome, Edge, Bitwarden, KeePass or 1Password CSV; the export file can be
  shredded afterwards.
* **Quiet by design**: copied passwords clear from the clipboard after 20 s and stay out of
  Windows clipboard history; the window is hidden from screenshots and screen recording; the vault
  locks after 5 minutes idle, on Windows lock and on sleep.
* **Ctrl+Alt+P** opens Sesame from anywhere; it waits in the tray.

English and Turkish.

## Download

From [Releases](../../releases): **Sesame.exe**, a single file, no install.

## Chrome extension

1. Open Sesame once (it registers itself with Chrome and Edge for the current user).
2. In Chrome open `chrome://extensions`, turn on **Developer mode**, choose **Load unpacked** and
   pick the folder from **Security › Chrome extension › Open folder** in Sesame.
3. Confirm the connection in Sesame the first time.

Shortcut in Chrome: **Ctrl+Shift+L**.

## Security

* Nothing leaves the PC. There is no network code; the firewall rule (Security › This PC) makes that
  a guarantee.
* Master key = HKDF( Argon2id(password) ‖ key file ). It wraps a random vault key; each entry is
  sealed again with a key derived from that vault key and the entry's ID.
* The file's header (including the Argon2id cost) is authenticated; a lowered cost is refused.
* Saves go to a temporary file first and replace the vault atomically; five rotating backups.
* Passwords are opened one at a time, only when shown, copied or filled.
* Back up both **vault.sesame** and **vault.skey** (Back up button). Without the key file the vault
  can't be opened, and the master password can't be recovered.

What no password manager can fully stop is malware already running on the PC. Sesame narrows it:
Windows Hello means no master password to type for a keylogger, key accounts need Hello on every
use, and **Security › This PC** checks memory integrity, Smart App Control, the firewall rule and
whether your everyday account is an administrator.

## Build

```
dotnet build Sesame.slnx
dotnet test
dotnet publish src/Sesame -c Release -r win-x64 --self-contained -p:PublishSingleFile=true
```

Icon: `tools/make-icon.ps1`.

---

# Sesame (Türkçe)

İnternete hiç çıkmayan parola kasası. Bütün girişlerin bilgisayarındaki tek, şifreli bir dosyada
durur. Hesap, bulut ve senkron yok; uygulamada ağ kodu hiç yok.

* Windows Hello ile yüz, parmak izi ya da PIN ile açılır.
* Chrome eklentisi yalnızca sen tıklayınca ve yalnızca doğru sitede doldurur; internete çıkamaz.
* Zayıf, tekrar kullanılan ve eski parolaları gösterir.
* Chrome, Edge, Bitwarden, KeePass ve 1Password'den içe aktarır.
* Kopyalanan parola 20 sn sonra silinir; pencere ekran görüntüsünde görünmez.

Kasa dosyasını (**vault.sesame**) ve anahtar dosyasını (**vault.skey**) birlikte yedekle.
Ana parola kurtarılamaz.

## License

MIT

## Code signing

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org). See [CODE_SIGNING_POLICY.md](CODE_SIGNING_POLICY.md).
