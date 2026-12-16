using System.Text;
using System.Text.Json.Nodes;
using Sesame.Core.Bridge;
using Sesame.Core.Crypto;
using Sesame.Core.Tools;
using Sesame.Core.Vault;

namespace Sesame.Tests;

public sealed class ToolsTests : IDisposable
{
    private static readonly KdfParams Fast = new(19 * 1024, 1, 1);
    private readonly string _dir = Directory.CreateTempSubdirectory("sesame-test-").FullName;
    private readonly byte[] _key = KeyFile.Generate();
    public void Dispose() => Directory.Delete(_dir, recursive: true);
    private Vault NewVault() => Vault.Create(Path.Combine(_dir, Guid.NewGuid() + ".sesame"), "pw", _key, Fast);

    [Theory]
    [InlineData("https://bank.com.tr", "https://bank.com.tr/login", true)]
    [InlineData("bank.com.tr", "https://www.bank.com.tr/", true)]
    [InlineData("https://www.bank.com.tr", "https://giris.bank.com.tr/", true)]
    [InlineData("https://bank.com.tr", "https://bank-login.com/", false)]
    [InlineData("https://bank.com.tr", "https://bank.com.tr.evil.io/", false)]
    [InlineData("https://bank.com.tr", "https://evilbank.com.tr/", false)]
    [InlineData("https://bank.com.tr", "http://bank.com.tr/", false)]          // no plain HTTP
    [InlineData("https://giris.bank.com.tr", "https://bank.com.tr/", false)]   // parent never gets a child's login
    [InlineData("", "https://bank.com.tr/", false)]
    [InlineData("http://localhost:3000", "http://localhost:3000/x", true)]
    public void Origin_matching_is_strict(string saved, string page, bool expected) =>
        Assert.Equal(expected, OriginMatch.Matches(saved, page));

    [Fact]
    public void Imports_chrome_csv_with_quotes_and_commas()
    {
        string csv = "﻿name,url,username,password,note\r\nBanka,https://bank.com.tr/,ben,\"p,a\"\"ss \",\"çok\nsatırlı\"\nboş,https://x.com,,,\n";
        var l = CsvImport.Parse(csv);
        var a = Assert.Single(l);
        Assert.Equal(("Banka", "ben", "p,a\"ss ", "çok\nsatırlı"), (a.Title, a.Username, a.Password, a.Notes));
    }

    [Fact]
    public void Imports_bitwarden_and_keepass_headers()
    {
        var bw = CsvImport.Parse("folder,favorite,type,name,notes,fields,reprompt,login_uri,login_username,login_password,login_totp\n,,login,Site,,,0,https://s.com,u1,p1,\n");
        Assert.Equal(("Site", "https://s.com", "u1", "p1"), (bw[0].Title, bw[0].Url, bw[0].Username, bw[0].Password));
        var kp = CsvImport.Parse("\"Group\",\"Title\",\"Username\",\"Password\",\"URL\",\"Notes\"\n\"Root\",\"K\",\"u2\",\"p2\",\"https://k.com\",\"n\"\n");
        Assert.Equal(("K", "https://k.com", "u2", "p2", "n"), (kp[0].Title, kp[0].Url, kp[0].Username, kp[0].Password, kp[0].Notes));
    }

    [Fact]
    public void Import_skips_duplicates()
    {
        using var v = NewVault();
        var logins = CsvImport.Parse("name,url,username,password\nA,https://a.com,u,p\nA,https://a.com,u,p\nA2,https://a.com,u,other\n");
        Assert.Equal((2, 1), CsvImport.AddTo(v, logins));
    }

    [Fact]
    public void Shred_removes_the_file()
    {
        string p = Path.Combine(_dir, "export.csv");
        File.WriteAllText(p, "name,password\nx,secret");
        CsvImport.ShredFile(p);
        Assert.False(File.Exists(p));
    }

    [Fact]
    public void Health_flags_weak_reused_and_old()
    {
        using var v = NewVault();
        var weak = v.Add(new Entry { Title = "w" }, "123456");
        var r1 = v.Add(new Entry { Title = "r1" }, "Same-Strong-Pass-99");
        var r2 = v.Add(new Entry { Title = "r2" }, "Same-Strong-Pass-99");
        var old = v.Add(new Entry { Title = "o", PasswordChanged = DateTimeOffset.UtcNow.AddYears(-2) }, PasswordGenerator.Generate());
        var good = v.Add(new Entry { Title = "g" }, "dört ilgisiz kelime burada yan yana");
        var rep = Health.Analyze(v);
        Assert.Equal(Issue.Weak, rep.Of(weak));
        Assert.Equal(Issue.Reused, rep.Of(r1) & rep.Of(r2));
        Assert.Equal(Issue.Old, rep.Of(old));
        Assert.Equal(Issue.None, rep.Of(good));
    }

    [Fact]
    public void Quick_unlock_roundtrip_and_wrong_key()
    {
        string path = Path.Combine(_dir, "q.sesame");
        byte[] kek = KeyFile.Generate(), sealedKey;
        using (var v = Vault.Create(path, "pw", _key, Fast)) { v.Add(new Entry { Title = "a" }, "pa"); v.Save(); sealedKey = v.SealVaultKey(kek); }
        using (var again = Vault.OpenWithSealedKey(path, sealedKey, kek)) Assert.Equal("pa", again.RevealPassword(again.Entries[0]));
        Assert.Throws<WrongCredentialsException>(() => Vault.OpenWithSealedKey(path, sealedKey, KeyFile.Generate()));
    }

    [Fact]
    public void Native_messaging_framing_roundtrips_and_rejects_huge()
    {
        var ms = new MemoryStream();
        NativeMessaging.Write(ms, "{\"a\":1}"u8);
        ms.Position = 0;
        Assert.Equal("{\"a\":1}", Encoding.UTF8.GetString(NativeMessaging.Read(ms)!));
        Assert.Null(NativeMessaging.Read(ms));
        var huge = new MemoryStream(BitConverter.GetBytes(10_000_000));
        Assert.Throws<InvalidDataException>(() => NativeMessaging.Read(huge));
    }

    private sealed class FakeHost(Vault? v, bool allow = true) : IBridgeHost
    {
        public Vault? Vault { get; set; } = v;
        public int Shown, Changed;
        public void ShowWindow() => Shown++;
        public Task<bool> ConfirmCriticalAsync(Entry e) => Task.FromResult(allow);
        public Task<bool> ConfirmSaveAsync(string host, string username, bool update) => Task.FromResult(allow);
        public void VaultChanged() => Changed++;
    }

    private static Task<JsonObject> Ask(BridgeService b, string json) => b.HandleAsync((JsonObject)JsonNode.Parse(json)!);

    [Fact]
    public async Task Bridge_lists_only_matching_logins_without_passwords()
    {
        using var v = NewVault();
        v.Add(new Entry { Title = "Bank", Url = "https://bank.com.tr", Username = "u" }, "secret1");
        v.Add(new Entry { Title = "Other", Url = "https://other.com", Username = "o" }, "secret2");
        var b = new BridgeService(new FakeHost(v));
        var r = await Ask(b, """{"type":"query","url":"https://www.bank.com.tr/login"}""");
        var logins = r["logins"]!.AsArray();
        Assert.Single(logins);
        Assert.DoesNotContain("secret", r.ToJsonString());
    }

    [Fact]
    public async Task Bridge_refuses_fill_for_another_site_and_honours_critical()
    {
        using var v = NewVault();
        var e = v.Add(new Entry { Title = "Bank", Url = "https://bank.com.tr", Username = "u", Critical = true }, "secret1");
        var ok = new BridgeService(new FakeHost(v, allow: true));
        var r = await Ask(ok, $$"""{"type":"fill","id":"{{e.Id}}","url":"https://bank.com.tr/"}""");
        Assert.Equal("secret1", (string?)r["password"]);
        r = await Ask(ok, $$"""{"type":"fill","id":"{{e.Id}}","url":"https://bank-com-tr.evil.io/"}""");
        Assert.Equal("notForThisSite", (string?)r["error"]);
        var no = new BridgeService(new FakeHost(v, allow: false));
        r = await Ask(no, $$"""{"type":"fill","id":"{{e.Id}}","url":"https://bank.com.tr/"}""");
        Assert.Equal("declined", (string?)r["error"]);
    }

    [Fact]
    public async Task Bridge_saves_new_and_updates_existing()
    {
        using var v = NewVault();
        var host = new FakeHost(v);
        var b = new BridgeService(host);
        await Ask(b, """{"type":"save","url":"https://shop.com/login","username":"me","password":"p1"}""");
        var r = await Ask(b, """{"type":"save","url":"https://shop.com/account","username":"ME","password":"p2"}""");
        Assert.True((bool)r["updated"]!);
        var e = Assert.Single(v.Entries);
        Assert.Equal("p2", v.RevealPassword(e));
        Assert.Equal("https://shop.com", e.Url);
        Assert.Equal(2, host.Changed);
        r = await Ask(b, """{"type":"save","url":"http://shop.com/","username":"x","password":"y"}""");
        Assert.Equal("insecure", (string?)r["error"]);
    }

    [Fact]
    public async Task Bridge_when_locked_reveals_nothing_and_shows_window()
    {
        var host = new FakeHost(null);
        var r = await Ask(new BridgeService(host), """{"type":"query","url":"https://a.com"}""");
        Assert.True((bool)r["locked"]!);
        Assert.Equal(1, host.Shown);
    }
}

public sealed class TrashAndHistoryTests : IDisposable
{
    private static readonly Sesame.Core.Crypto.KdfParams Fast = new(19 * 1024, 1, 1);
    private readonly string _dir = Directory.CreateTempSubdirectory("sesame-test-").FullName;
    private readonly byte[] _key = Sesame.Core.Crypto.KeyFile.Generate();
    private string P => Path.Combine(_dir, "v.sesame");
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Vault_key_is_encrypted_while_in_memory()
    {
        using var v = Sesame.Core.Vault.Vault.Create(P, "pw", _key, Fast);
        byte[] wrap = new byte[32];
        byte[] plain = Sesame.Core.Crypto.Aead.Open(wrap, v.SealVaultKey(wrap), "sesame/quick-unlock/v1"u8);
        var held = (byte[])typeof(Sesame.Core.Vault.Vault).GetField("_vaultKey", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(v)!;
        Assert.NotEqual(plain, held);
        // And it still works.
        var e = v.Add(new Sesame.Core.Vault.Entry { Title = "a" }, "secret");
        Assert.Equal("secret", v.RevealPassword(e));
    }

    [Fact]
    public void Totp_secret_is_sealed_and_survives_reopen()
    {
        using (var v = Sesame.Core.Vault.Vault.Create(P, "pw", _key, Fast))
        {
            var e = v.Add(new Sesame.Core.Vault.Entry { Title = "a" }, "p");
            Assert.Throws<FormatException>(() => v.SetTotp(e, "nope"));
            v.SetTotp(e, "JBSWY3DPEHPK3PXP");
            v.Save();
        }
        using var r = Sesame.Core.Vault.Vault.Open(P, "pw", _key);
        Assert.Equal("JBSWY3DPEHPK3PXP", r.RevealTotp(r.Entries[0]));
    }

    [Fact]
    public void Changing_a_password_keeps_the_last_five()
    {
        using var v = Sesame.Core.Vault.Vault.Create(P, "pw", _key, Fast);
        var e = v.Add(new Sesame.Core.Vault.Entry { Title = "a" }, "p0");
        for (int i = 1; i <= 7; i++) v.Update(e, "p" + i);
        Assert.Equal(5, e.History.Count);
        Assert.Equal("p6", v.RevealHistory(e, e.History[0]));
        Assert.Equal("p2", v.RevealHistory(e, e.History[4]));
        v.Update(e, newNotes: "n"); // same password: no new history
        Assert.Equal(5, e.History.Count);
    }

    [Fact]
    public void Deleted_logins_go_to_the_trash_and_come_back()
    {
        using var v = Sesame.Core.Vault.Vault.Create(P, "pw", _key, Fast);
        var e = v.Add(new Sesame.Core.Vault.Entry { Title = "a" }, "p");
        v.Remove(e);
        Assert.Empty(v.Entries);
        Assert.Single(v.Trash);
        v.Restore(e);
        Assert.Single(v.Entries);
        Assert.False(v.Purge(e)); // only from the trash
        v.Remove(e);
        Assert.True(v.Purge(e));
        Assert.Empty(v.Trash);
    }

    [Fact]
    public void Trash_empties_itself_after_thirty_days()
    {
        using (var v = Sesame.Core.Vault.Vault.Create(P, "pw", _key, Fast))
        {
            var old = v.Add(new Sesame.Core.Vault.Entry { Title = "old" }, "p");
            var recent = v.Add(new Sesame.Core.Vault.Entry { Title = "recent" }, "p");
            v.Remove(old); v.Remove(recent);
            old.Deleted = DateTimeOffset.UtcNow.AddDays(-31);
            v.Save();
        }
        using var again = Sesame.Core.Vault.Vault.Open(P, "pw", _key);
        Assert.Equal("recent", Assert.Single(again.Trash).Title);
    }
}

public sealed class RecoveryTests : IDisposable
{
    private static readonly Sesame.Core.Crypto.KdfParams Fast = new(19 * 1024, 1, 1);
    private readonly string _dir = Directory.CreateTempSubdirectory("sesame-test-").FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Recovery_code_opens_without_password_or_key_file()
    {
        string path = Path.Combine(_dir, "v.sesame");
        string code = Sesame.Core.Vault.Recovery.NewCode();
        byte[] blob;
        using (var v = Sesame.Core.Vault.Vault.Create(path, "pw", Sesame.Core.Crypto.KeyFile.Generate(), Fast))
        {
            v.Add(new Sesame.Core.Vault.Entry { Title = "a" }, "secret");
            v.Save();
            blob = Sesame.Core.Vault.Recovery.Seal(v, code);
        }
        Assert.Matches("^([A-Z2-9]{4}-){5}[A-Z2-9]{4}$", code);
        // typed loosely: lower case, spaces instead of dashes
        using (var r = Sesame.Core.Vault.Recovery.Open(path, blob, code.ToLowerInvariant().Replace('-', ' ')))
            Assert.Equal("secret", r.RevealPassword(r.Entries[0]));
        Assert.Throws<Sesame.Core.Vault.WrongCredentialsException>(() => Sesame.Core.Vault.Recovery.Open(path, blob, Sesame.Core.Vault.Recovery.NewCode()));
    }
}

public sealed class TotpTests
{
    [Theory] // RFC 6238 appendix B
    [InlineData("SHA1", "12345678901234567890", 59, "94287082")]
    [InlineData("SHA256", "12345678901234567890123456789012", 59, "46119246")]
    [InlineData("SHA512", "1234567890123456789012345678901234567890123456789012345678901234", 59, "90693936")]
    [InlineData("SHA1", "12345678901234567890", 1111111109, "07081804")]
    public void Rfc6238Vectors(string algo, string secret, long t, string expected) =>
        Assert.Equal(expected, new Totp(Encoding.ASCII.GetBytes(secret), 8, 30, algo).Code(DateTimeOffset.FromUnixTimeSeconds(t)));

    [Fact]
    public void ParsesLinksAndSecrets()
    {
        // "12345678901234567890" in Base32
        const string b32 = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";
        var a = Totp.Parse("otpauth://totp/Site:me?secret=" + b32 + "&issuer=Site&digits=8");
        Assert.NotNull(a);
        Assert.Equal(8, a.Digits);
        Assert.Equal("94287082", a.Code(DateTimeOffset.FromUnixTimeSeconds(59)));
        Assert.NotNull(Totp.Parse("gezd gnbv gy3t qojq gezd gnbv gy3t qojq"));
        Assert.Null(Totp.Parse("not a key"));
        Assert.Null(Totp.Parse("otpauth://hotp/x?secret=" + b32));
        Assert.Equal(1, new Totp([1], 6, 30).SecondsLeft(DateTimeOffset.FromUnixTimeSeconds(59)));
    }
}

public sealed class CommonPasswordTests
{
    [Theory]
    [InlineData("password", true)]
    [InlineData("Password123!", true)]
    [InlineData("qwertyuiop", true)]
    [InlineData("Kuzey-Ruzgari-47!", false)]
    public void Detects_common_passwords(string pwd, bool common) => Assert.Equal(common, Health.IsCommon(pwd));

    [Fact]
    public void Ten_character_common_password_is_weak() => Assert.True(Health.IsWeak("Qwertyuiop1!"));
}

public sealed class PassphraseTests
{
    [Theory]
    [InlineData("en")]
    [InlineData("tr")]
    public void Words_are_strong_and_readable(string lang)
    {
        string p = PasswordGenerator.Words(5, lang);
        Assert.Equal(5, p.Split('-').Length);
        Assert.Contains(p, char.IsDigit);
        Assert.False(Health.IsWeak(p));
        Assert.NotEqual(p, PasswordGenerator.Words(5, lang));
    }
}
