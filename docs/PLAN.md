# Bastion — plan

Yerel, ağsız parola kasası. Malthen ailesi (Kestrel, Hangar, Lumen, Dusk) ile aynı yapı ve görünüm.
Tek hedef: **sızma olmaması.** Diğer her karar buna göre verildi.

> Ad önerisi: **Bastion** (kale burcu). Alternatif: Keep, Vault, Ward. Karar senin.

---

## 1. Araştırmanın sonucu

| Kaynak | Bulgu | Plana etkisi |
|---|---|---|
| NIST SP 800-63B | Benzersiz, uzun parolalar + parola yöneticisi önerilir | Üretici varsayılanı 20+ karakter; tekrar kullanım raporu |
| Bonneau ve ark. 2012 | Parolanın yerini tam alan yöntem yok | Parola + ikinci faktör (anahtar dosyası) |
| Li ve ark. 2014, Silver ve ark. 2014 | Açıkların çoğu tarayıcı eklentisi ve otomatik doldurmada | Eklenti var ama yalnızca tıklamayla doldurur, tam köken eşleşmesi, ağ izni yok (§4a) |
| Oesch & Ruoti 2020 | Otomatik doldurma hâlâ en zayıf halka | Kopyala → pano 20 sn sonra temizlenir |
| LastPass 2022 | Bulutta çalınan kasalar zayıf ana parolalarda kırıldı | Bulut yok; Argon2id; anahtar dosyası |
| 1Password "Secret Key" | Ana parolaya eklenen 128 bit cihaz anahtarı kaba kuvveti imkânsız kılar | Anahtar dosyası zorunlu |
| Bitwarden | İki katmanlı anahtar: ana anahtar → kasa anahtarını sarar | Aynı yapı; parola değişimi hızlı ve güvenli |
| KeePassXC (KDBX4) | Yerel tek dosya, Argon2id, başlık bütünlüğü (HMAC) | Aynı ilke |
| Proton Pass | Kayıt başına ayrı anahtar | Aynı ilke |
| OWASP Password Storage | Argon2id önerilir | KDF = Argon2id, yüksek bellek |

---

## 2. Tehdit modeli: "sızma" ne demek, nasıl kapanıyor

| Sızma yolu | Önlem |
|---|---|
| **Ağ üzerinden** (sunucu, senkron, telemetri, güncelleme) | Uygulamada **hiç ağ kodu yok.** Kurulum Windows Güvenlik Duvarı'na giden bağlantı engeli kuralı ekler. Güncelleme yalnızca elle ya da Store üzerinden. |
| **Kasa dosyası çalınırsa** | AES-256-GCM + Argon2id (≈1 GiB bellek, ≈1 sn) + 256 bit anahtar dosyası. Anahtar dosyası olmadan kaba kuvvet gerçekçi değil. |
| **Dosya kurcalanırsa** | GCM bütünlük etiketi; bozuk veya değiştirilmiş dosya açılmaz. Kayıt sırasında önce geçici dosyaya yazılır, sonra atomik olarak değiştirilir. 5 dönen yedek tutulur. |
| **Bellekten** | Parolalar yalnız gösterilince ya da kopyalanınca çözülür. Anahtar sabitlenmiş bellekte tutulur ve iş bitince sıfırlanır. Boşta 5 dk, ekran kilidi veya uyku olunca kasa otomatik kilitlenir. |
| **Panodan** | Windows pano geçmişine ve bulut panosuna düşmez (ilgili pano bayrakları ayarlanır). 20 sn sonra pano temizlenir. |
| **Ekrandan** | Pencere ekran görüntüsü ve kayıt dışında tutulur (WDA_EXCLUDEFROMCAPTURE). Parolalar varsayılan olarak gizli. |
| **Diskte iz** | Arama dizini, küçük resim önbelleği ve günlük dosyalarında hiçbir sır yok. Hata günlüklerinde kayıt içeriği yazılmaz. |
| **Chrome'dan içe aktarma** | CSV okunur, ardından üzerine yazılıp silinir. Kullanıcıya Chrome'daki parolaları silmesi hatırlatılır. |
| **Tedarik zinciri** | Az sayıda bağımlılık: .NET'in yerleşik AES-GCM'i + tek bir Argon2id kütüphanesi (sürüm sabitlenir, hash doğrulanır). |

### 2a. Kalan risk: bilgisayarda zararlı yazılım (keylogger, RAT, bilgi çalan yazılım)

Hiçbir yazılım, ele geçirilmiş bir bilgisayarda %100 koruma sağlayamaz. Ama hasarı neredeyse sıfıra indirmek mümkün. Bunun için dört katman var; hepsi konforu koruyacak şekilde seçildi:

| Katman | Ne yapar | Konfor |
|---|---|---|
| **1. Parola yazmamak** | Kasa Windows Hello (yüz ya da PIN, anahtar TPM'de) veya YubiKey ile açılır. Ana parola yalnızca haftada bir yazılır. Keylogger'ın yakalayacağı bir şey kalmaz. | Daha da rahat: yüze bakınca açılıyor |
| **2. Kasa hiç tamamen açık durmaz** | Bellekte yalnızca sarılı (şifreli) anahtar durur. Her kayıt, ihtiyaç anında tek tek çözülür ve hemen silinir. Bir bellek dökümü en fazla o anki tek kaydı ele geçirir. | Fark edilmez |
| **3. Hassas kayıtlarda onay** | "Kritik" işaretli kayıtlar (e-posta, banka, kasa ayarları) her kullanımda Windows Hello ister. Zararlı yazılım arka planda bu onayı veremez. | Yalnızca birkaç kayıtta, tek bakış |
| **4. Parolanın kendisini değersizleştirmek** | **En güçlü katman.** Passkey destekleyen her sitede passkey kullanılır. Özel anahtar TPM'de ya da YubiKey'de durur ve dışarı çıkarılamaz, kopyalanamaz. Diğer sitelerde 2FA açılır. Böylece parola çalınsa bile tek başına işe yaramaz. Bastion'un Sağlık ekranı "passkey'e geçebilirsin" ve "2FA kapalı" uyarıları gösterir. | Passkey, paroladan daha hızlı |

**Bilgisayarın kendisini sertleştirme** (tek seferlik kurulum, Bastion'un ilk açılış kontrol listesinde gösterilir; Kestrel'e de eklenebilir):
- Günlük işler yönetici olmayan bir hesapla yapılır. Bu tek başına zararlı yazılımların büyük kısmını etkisiz bırakır.
- Windows Güvenlik'te Bellek Bütünlüğü (HVCI) ve Akıllı Uygulama Denetimi (Smart App Control) açılır.
- Chrome'da yalnızca gerekli eklentiler kalır. Eklentiler en sık kullanılan bilgi çalma yollarından biri.
- Korsan yazılım ve crack kullanılmaz. Bilgi çalan yazılımların (infostealer) bir numaralı bulaşma yolu bunlar.

**Araştırılacak (uygulama aşamasında doğrulanacak):** Windows 11'deki VBS enclave desteği, yani üçüncü taraf uygulamalar için yalıtılmış bellek bölgesi. Kasa anahtarı enclave içinde tutulursa, yönetici yetkisindeki zararlı yazılım bile anahtarı okuyamaz. Kod imzalama koşulları ve uygulanabilirliği kontrol edilecek. Uygun değilse katman 2 ile devam edilir.

---

## 3. Kriptografi tasarımı

```
Ana parola ─┐
            ├─ Argon2id(salt, m≈1 GiB, t=3, p=4) ──► Ana anahtar (256 bit)
Anahtar dosyası (256 bit, rastgele) ─┘   (HKDF ile birleştirilir)

Ana anahtar ──sarar (AES-256-GCM)──► Kasa anahtarı (rastgele, 256 bit)
Kasa anahtarı ──HKDF(kayıt kimliği)──► Kayıt anahtarı ──AES-256-GCM──► Kayıt
```

- Argon2id parametreleri ilk kurulumda makineye göre ayarlanır (≈1 sn hedef) ve dosya başlığına yazılır.
- Her yazımda yeni, rastgele bir nonce üretilir. Başlık, ek doğrulanmış veri (AAD) olarak şifrelemeye bağlanır.
- Ana parola değişince yalnızca kasa anahtarının sarmalı yenilenir.
- **Windows Hello:** Kasa anahtarı TPM'e bağlı bir anahtarla (Windows Hello / DPAPI-NG) ayrıca sarılır. Yüz ya da PIN ile açılır. Haftada bir ve yeniden başlatmadan sonra ana parola sorulur.
- **Kurtarma:** Kurulumda yazdırılabilir bir kurtarma sayfası üretilir (anahtar dosyasının kopyası + 24 kelimelik kurtarma kodu). Kâğıtta saklanır.
- **Kural:** Kripto algoritmalarını biz yazmıyoruz. Yalnızca yerleşik ve denetlenmiş kütüphaneler kullanılır. Hangi kütüphanenin hangi sürümünün kullanılacağı uygulama aşamasında güncel dokümantasyondan doğrulanır.

Dosya: `%LOCALAPPDATA%\Bastion\vault.bastion` (ya da kullanıcının seçtiği konum: USB bellek dahil).

---

## 4. Özellikler

**v1.0 (çekirdek)**
- Kayıt: site, kullanıcı adı, parola, not, etiket, sık kullanılan
- Hızlı arama (Ctrl+F; kasa açılınca odak doğrudan aramada)
- Parola üretici: rastgele karakter ya da kelime tabanlı (Türkçe ve İngilizce kelime listesi)
- Kopyala → 20 sn sonra pano temizlenir; parolayı göster/gizle
- Sağlık raporu: zayıf, tekrar kullanılan ve eski parolalar (yerelde hesaplanır, ağ yok)
- Chrome / Bitwarden / KeePass CSV içe aktarma; şifreli dışa aktarma
- Otomatik kilit, Windows Hello ile açılış, dönen yedekler
- Global kısayol (ör. Win+Shift+P): hızlı arama penceresi

**Sonra (kullanıcı isterse)**
- TOTP (2FA kodu) üretimi: 2FA kodunu aynı kasada tutmak kasayı tek kilide bağlar, bu yüzden isteğe bağlı
- Passkey kayıtları
- Telefon: kasa dosyasının USB ya da yerel ağ üzerinden aktarılması (bulut kullanılmaz)

**Bilerek yok:** bulut senkronu, sayfa açılır açılmaz otomatik doldurma, telemetri, otomatik güncelleme denetimi.

---

## 4a. Chrome eklentisi: güvenli tasarım

Literatürdeki açıklar eklentinin kendisinden değil, **kötü tasarlanmış** eklentilerden çıkıyor (Li 2014, Silver 2014, Oesch 2020). Eklenti, bu açıkları tek tek kapatacak şekilde tasarlandı:

| Bilinen açık | Bastion eklentisindeki önlem |
|---|---|
| Sayfa açılınca kendiliğinden doldurma (görünmez form ile parola çalma) | **Doldurma yalnızca kullanıcı eylemiyle olur:** alandaki ikona tıklama ya da Ctrl+Shift+L. Gizli veya görünmez alanlar hiçbir zaman doldurulmaz. |
| Yanlış siteye doldurma (oltalama, benzer alan adı) | Tam köken eşleşmesi: şema + alan adı (Public Suffix List ile). `garanti.com.tr` kaydı `garanti-giris.com` sitesinde **hiç önerilmez.** HTTP sayfalarda doldurma yok. |
| Farklı kökenden iframe içine doldurma | Yalnızca üst çerçeve ya da aynı kökenden çerçeve doldurulur. |
| Eklentinin kendi sunucusu veya senkronu | Eklentinin **ağ izni yok.** Masaüstü uygulamasıyla yalnızca Chrome Native Messaging üzerinden konuşur (yerel süreç, stdio). İnternete hiçbir şey gitmez. |
| Eklentide sır saklanması | Eklenti hiçbir şey saklamaz. Her istekte yalnızca o sitenin tek kaydını alır, doldurur ve unutur. |
| Başka bir uygulamanın kendini Bastion yerine koyması | İlk kullanımda eşleştirme yapılır: iki tarafta aynı 6 haneli kod gösterilir ve onaylanır, ardından oturum anahtarıyla şifreli iletişim kurulur. Masaüstü uygulaması yalnızca kendi eklenti kimliğini kabul eder. |
| Geniş izinler | Minimum izin: `activeTab`, `nativeMessaging`, `scripting`. "Tüm siteleri oku" izni istenmez. |
| Kritik kayıtlar | Katman 3 burada da geçerli: kritik kayıtlar doldurulmadan önce Windows Hello onayı istenir. |

**Ek kolaylıklar:**
- Yeni giriş ya da parola değişikliği algılanınca "Bastion'a kaydet" önerisi gösterilir. Kaydetme yine kullanıcı onayıyla olur.
- Kayıt formunda güçlü parola üretme.
- Passkey: Chrome'un passkey isteği (WebAuthn) Windows Hello'ya bırakılır, Bastion yalnızca hangi sitede passkey olduğunu kaydeder.

**Dağıtım:** Chrome Web Store'da "liste dışı" (unlisted) yayın; yalnızca bağlantıyı bilen kurabilir. Geliştirici modunda paketlenmemiş eklenti kullanılmaz, çünkü Chrome her açılışta uyarı verir ve bu yöntem güvenli değil. Native Messaging kaydı kurulumda HKCU kayıt defterine yazılır. Manifest V3; API ayrıntıları uygulama aşamasında güncel Chrome dokümantasyonundan doğrulanır.

**Proje:** `extension/` klasörü, TypeScript, harici bağımlılık yok. Eklenti kodu masaüstü uygulamasıyla aynı repoda durur.

---

## 5. UI/UX — Malthen ailesi

Kestrel `docs/DESIGN.md` ve `Tokens.xaml` aynen temel alınır.

- **Teknoloji:** net10.0-windows WPF, Fluent tema, Mica, başlık çubuğu yok (WindowChrome), Segoe UI Variable + Segoe Fluent Icons. EN/TR.
- **Standartlar:** ISO 9241-110/112/125/171, WCAG 2.2 AA (metin kontrastı ≥ 4.5:1, dokunma hedefleri ≥ 32 px, görünür odak, tam klavye kullanımı).
- **Tokenlar:** Kestrel ile aynı tip ölçeği (28/20/16/14/12), 4 px ızgara, 4/8 px köşe yarıçapı, 150–250 ms hareket.
- **Vurgu rengi:** Malthen'de her uygulamanın kendi rengi var (Kestrel kehribar, Lumen şampanya-altın). Bastion için **çelik-turkuaz** öneriyorum: koyu temada `#4FB3A9`, açık temada `#1F6F68` (kontrastlar uygulamada ölçülecek). Mor kullanılmaz.
- **Ekranlar:**
  1. **Kilit ekranı:** ortada ikon, tek parola alanı, Windows Hello düğmesi. Sakin, korkutmayan bir ekran.
  2. **Kasa:** NavRail (Tümü, Sık kullanılanlar, Etiketler, Sağlık, Üretici, Ayarlar) + liste + ayrıntı paneli. Ekran genişliğine göre Kestrel'deki gibi 1280 / 800 eşikleri.
  3. **Hızlı arama:** küçük, ortalanmış pencere. Yaz → Enter ile kopyala → pencere kapanır.
  4. **Sağlık:** Kestrel'deki StatCard ve HealthRing bileşenleri. Örnek dil: "12 parola güçlendirilebilir"; "tehlike" gibi alarm dili kullanılmaz.
- **Metin dili:** kısa, fiille başlayan cümleler. Renk tek başına anlam taşımaz; yanında her zaman ikon ya da kelime olur.
- **Onay penceresi** yalnızca geri dönüşü olmayan işlemlerde açılır (kayıt silme, kasayı silme).

## 6. İkon

Koyu arduvaz zemin üzerinde bir squircle (Kestrel ile aynı tuval). Ortada üstten görülen bir **kale burcu**: üstte mazgallı, gövdesinde anahtar deliği biçimli tek, parlak bir boşluk var. Gövde turkuaz, anahtar deliği açık renk (Kestrel'deki göz noktasının karşılığı). 16 px boyutta yalnızca burç silueti ile anahtar deliği kalır. `tools/make-icon.ps1` Kestrel'den uyarlanır.

---

## 7. Proje yapısı

```
Bastion/
  src/Bastion/          WPF arayüzü
  src/Bastion.Core/     kasa formatı, kripto, içe aktarma (arayüzden bağımsız)
  tests/Bastion.Tests/  kripto test vektörleri, bozuk dosya, yanlış parola, tur testleri
  docs/DESIGN.md, docs/SECURITY.md (tehdit modeli + dosya formatı)
  installer/, tools/build-setup.ps1, tools/make-icon.ps1
```

## 8. Aşamalar

| # | İş | Bitiş ölçütü |
|---|---|---|
| 1 | Core: dosya formatı, Argon2id, AES-GCM, anahtar sarma | Test vektörleri geçer; yanlış parola ve kurcalanmış dosya reddedilir |
| 2 | Core: kayıt CRUD, atomik kayıt, yedekler, içe aktarma | Kesinti testi: kayıt sırasında süreç öldürülünce veri kaybı olmaz |
| 3 | UI: kilit ekranı, kasa, ayrıntı, üretici | Gerçek tıklamayla (UIA) doğrulanır |
| 4 | Koruma: otomatik kilit, pano, ekran görüntüsü engeli, Windows Hello | Pano geçmişinde iz yok; ekran görüntüsünde pencere siyah |
| 5 | Sağlık, hızlı arama, kısayol | — |
| 6 | Güvenlik incelemesi (`/security-review` + elle denetim), ağ çağrısı taraması | Derlenmiş dosyada ağ API'si kullanılmaz; güvenlik duvarı kuralı çalışır |
| 7 | Chrome eklentisi + Native Messaging + eşleştirme | Benzer alan adında öneri çıkmaz; gizli alan doldurulmaz; eklentinin ağ isteği sıfır |
| 8 | Kritik kayıt onayı, passkey/2FA uyarıları, sertleştirme kontrol listesi; VBS enclave araştırması | — |
| 9 | İkon, kurulum (Inno, kullanıcı başına), README, Web Store liste dışı yayın | — |

**Depo:** Önerim public repo. Kodun açık olması güveni artırır, kişisel veri zaten repoya girmez. İstersen private da olabilir; karar senin.
