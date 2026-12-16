using Sesame.Controls;

namespace Sesame;

/// <summary>The answers people look for, in plain words: how Sesame works, why to trust it, what it can't do.</summary>
internal static class Explainers
{
    // Segoe Fluent Icons
    private const string Pc = "", Key = "", File = "", Lock = "", Globe = "", Code = "",
        Shield = "", Hide = "", Person = "", Warn = "", Usb = "", Cloud = "",
        Bug = "", Check = "", Doc = "", Finger = "";

    public static string HowTitle => Loc.T("How Sesame works", "Sesame nasıl çalışır");
    public static Step[] How =>
    [
        new([Pc], Loc.T("Your passwords stay on this PC", "Parolaların bu bilgisayarda kalır"),
            Loc.T("Sesame keeps them in one encrypted file on this computer. No account, no cloud, no company server.",
                  "Sesame onları bu bilgisayarda tek bir şifreli dosyada tutar. Hesap yok, bulut yok, şirket sunucusu yok.")),
        new([Key, File, Lock], Loc.T("Two keys open the vault", "Kasayı iki anahtar açar"),
            Loc.T("Your master password and a key file on this PC open it together. Someone with only the file, or only the password, gets nothing.",
                  "Ana parolan ve bu bilgisayardaki anahtar dosyası kasayı birlikte açar. Yalnız dosyası ya da yalnız parolası olan hiçbir şey elde edemez."), Flow: true),
        new([Lock], Loc.T("Locked, even while open", "Açıkken bile kilitli"),
            Loc.T("Each password stays encrypted until you show or copy it. Other apps can't read Sesame's memory, and it locks itself when you step away.",
                  "Her parola sen gösterene ya da kopyalayana kadar şifreli kalır. Diğer uygulamalar Sesame'in belleğini okuyamaz; başından kalkınca kendini kilitler.")),
        new([Pc, Cloud], Loc.T("Nothing goes online", "Hiçbir şey internete çıkmaz"),
            Loc.T("Sesame has no internet code at all. Even the Chrome extension talks to it only inside this PC.",
                  "Sesame'de internete bağlanan hiçbir kod yok. Chrome eklentisi bile onunla yalnız bu bilgisayarın içinde konuşur."), Flow: true, Blocked: true),
    ];

    public static string TrustTitle => Loc.T("Why you can trust it", "Neden güvenebilirsin");
    public static Step[] Trust =>
    [
        new([Code], Loc.T("Open for anyone to check", "Herkesin incelemesine açık"),
            Loc.T("Every line of Sesame is public on GitHub. Nothing is hidden, and anyone can verify what it does.",
                  "Sesame'in her satırı GitHub'da herkese açık. Gizli hiçbir şey yok; ne yaptığını herkes doğrulayabilir.")),
        new([Shield], Loc.T("Well-studied encryption", "Köklü şifreleme"),
            Loc.T("AES-256 and Argon2id are widely used, openly studied standards. Guessing your master password takes enormous time and memory per try.",
                  "AES-256 ve Argon2id yaygın kullanılan, açıkça incelenmiş standartlardır. Ana parolanı tahmin etmek her denemede çok büyük zaman ve bellek ister.")),
        new([Globe, Lock], Loc.T("Safer than passwords saved in a browser", "Tarayıcıya kaydedilen parolalardan daha korunaklı"),
            Loc.T("Browsers usually unlock saved passwords as soon as you sign in to Windows, so a program running on your PC can often read them. Sesame's vault stays locked until you open it yourself, and a copied vault file is useless.",
                  "Tarayıcılar kaydedilen parolaları genelde Windows'a girdiğin anda açar; bu yüzden bilgisayarında çalışan bir program çoğu zaman onları okuyabilir. Sesame'in kasası sen açana kadar kilitli kalır; kopyalanan kasa dosyası işe yaramaz."), Flow: true, Blocked: false),
        new([Hide], Loc.T("It guards your screen", "Ekranını da korur"),
            Loc.T("Sesame hides from screenshots and screen sharing, covers itself when you switch away and wipes copied passwords after 20 seconds.",
                  "Sesame ekran görüntüsünde ve paylaşımda görünmez, başka pencereye geçince kendini örter, kopyalanan parolayı 20 saniyede siler.")),
        new([Person], Loc.T("Only you hold the keys", "Anahtarlar yalnız sende"),
            Loc.T("No one else can open your vault — not us, not anyone. That's also why your recovery code and backups matter.",
                  "Kasanı senden başka kimse açamaz — biz de dahil. Kurtarma kodun ve yedeklerin bu yüzden önemli.")),
    ];

    public static string RiskTitle => Loc.T("Risks and responsibility", "Riskler ve sorumluluk");
    public static Step[] Risks =>
    [
        new([Bug, Pc], Loc.T("A virus already on your PC", "Bilgisayarında zaten bir virüs varsa"),
            Loc.T("No password app can stop malware running with admin rights: it can see what you type and what's on screen. Keep Windows updated, use a standard account and open Sesame with Windows Hello.",
                  "Hiçbir parola uygulaması yönetici yetkisiyle çalışan bir zararlıyı durduramaz: yazdığını ve ekrandakini görebilir. Windows'u güncel tut, standart hesap kullan, Sesame'i Windows Hello ile aç."), Flow: true, Warn: true),
        new([Key, Lock], Loc.T("If you forget your master password", "Ana parolanı unutursan"),
            Loc.T("Without your master password or recovery code, nobody can open the vault — not even us. Create a recovery code and keep it on paper.",
                  "Ana parolan ya da kurtarma kodun olmadan kasayı kimse açamaz — biz bile. Bir kurtarma kodu oluştur ve kâğıtta sakla."), Flow: true, Blocked: true, Warn: true),
        new([Usb], Loc.T("Backups need care", "Yedeklere dikkat"),
            Loc.T("A backup holds the vault and its key file together, so only your master password protects it. Keep backup sticks somewhere safe.",
                  "Yedekte kasa ve anahtar dosyası birlikte durur; onu yalnız ana parolan korur. Yedek belleği güvenli bir yerde sakla."), Warn: true),
        new([Code], Loc.T("A young, independent project", "Genç ve bağımsız bir proje"),
            Loc.T("Sesame is new and hasn't been audited by an independent security firm yet. Big browsers have large security teams; Sesame's strength is that it stays offline and keeps your vault locked.",
                  "Sesame yeni ve henüz bağımsız bir güvenlik firması tarafından denetlenmedi. Büyük tarayıcıların geniş güvenlik ekipleri var; Sesame'in gücü ise internete çıkmaması ve kasanı kilitli tutması."), Warn: true),
        new([Doc], Loc.T("No warranty", "Garanti yoktur"),
            Loc.T("Sesame is free software, provided \"as is\" without warranty of any kind (MIT License). You are responsible for your master password, recovery code and backups. The developer is not liable for lost data or any damage arising from its use.",
                  "Sesame ücretsiz bir yazılımdır ve hiçbir garanti olmaksızın \"olduğu gibi\" sunulur (MIT Lisansı). Ana parolandan, kurtarma kodundan ve yedeklerinden sen sorumlusun. Geliştirici, kullanımdan doğan veri kaybından ya da herhangi bir zarardan sorumlu tutulamaz."), Warn: true),
    ];

    public static string ExtTitle => Loc.T("How the Chrome extension works", "Chrome eklentisi nasıl çalışır");
    public static Step[] Extension =>
    [
        new([Globe, Pc], Loc.T("Chrome asks Sesame, on this PC", "Chrome, bu bilgisayardaki Sesame'e sorar"),
            Loc.T("The extension can't see your vault. It asks the Sesame app on this PC, through a private local channel — never over the internet.",
                  "Eklenti kasanı göremez. Bu bilgisayardaki Sesame'e özel, yerel bir kanaldan sorar — internet üzerinden asla."), Flow: true),
        new([Globe, Check], Loc.T("Only on the right site", "Yalnız doğru sitede"),
            Loc.T("Sesame checks the exact site address itself before filling. A look-alike site gets nothing.",
                  "Sesame doldurmadan önce site adresini kendisi kontrol eder. Benzer görünen sahte bir site hiçbir şey alamaz."), Flow: true),
        new([Finger], Loc.T("Important logins ask first", "Önemli girişler önce sorar"),
            Loc.T("For logins you mark as protected, Windows Hello confirms it's you before anything is filled.",
                  "Korumalı işaretlediğin girişlerde, doldurmadan önce Windows Hello senin olduğunu doğrular.")),
    ];
}
