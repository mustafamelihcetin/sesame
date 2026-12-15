using System.Security.Cryptography;
using Bastion.Core.Crypto;
using Bastion.Core.Tools;
using Bastion.Core.Vault;

namespace Bastion.Tests;

public sealed class VaultTests : IDisposable
{
    private static readonly KdfParams Fast = new(19 * 1024, 1, 1);
    private readonly string _dir = Directory.CreateTempSubdirectory("bastion-test-").FullName;
    private readonly byte[] _key = KeyFile.Generate();
    private string VaultPath => Path.Combine(_dir, "v.bastion");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Argon2id_matches_RFC9106_test_vector()
    {
        byte[] tag = Kdf.Argon2id(Fill(32, 1), Fill(16, 2), new KdfParams(32, 3, 4), 32, Fill(8, 3), Fill(12, 4));
        Assert.Equal("0d640df58d78766c08c037a34a8b53c9d01ef0452d75b65eb52520e96b01e659", Convert.ToHexStringLower(tag));
    }

    [Fact]
    public void Roundtrip_keeps_entries_and_secrets()
    {
        using (var v = Vault.Create(VaultPath, "doğru at pil zımba", _key, Fast))
        {
            v.Add(new Entry { Title = "Örnek", Url = "https://example.com", Username = "ben" }, "s3cr3t-ğüş", "not");
            v.Save();
        }
        using var again = Vault.Open(VaultPath, "doğru at pil zımba", _key);
        var e = Assert.Single(again.Entries);
        Assert.Equal("ben", e.Username);
        Assert.Equal("s3cr3t-ğüş", again.RevealPassword(e));
        Assert.Equal("not", again.RevealNotes(e));
    }

    [Fact]
    public void Secrets_never_appear_in_the_file()
    {
        using (var v = Vault.Create(VaultPath, "pw", _key, Fast))
        {
            v.Add(new Entry { Title = "GizliBaşlık", Username = "gizlikullanici" }, "GizliParola123");
            v.Save();
        }
        string raw = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(VaultPath));
        Assert.DoesNotContain("Gizli", raw);
        Assert.DoesNotContain("gizli", raw);
    }

    [Fact]
    public void Wrong_password_or_key_file_is_rejected()
    {
        Vault.Create(VaultPath, "pw", _key, Fast).Dispose();
        Assert.Throws<WrongCredentialsException>(() => Vault.Open(VaultPath, "PW", _key));
        Assert.Throws<WrongCredentialsException>(() => Vault.Open(VaultPath, "pw", KeyFile.Generate()));
    }

    [Theory]
    [InlineData(20)]   // salt (header)
    [InlineData(70)]   // wrapped key
    [InlineData(-5)]   // body tag
    public void Any_tampered_byte_is_rejected(int offset)
    {
        using (var v = Vault.Create(VaultPath, "pw", _key, Fast)) { v.Add(new Entry { Title = "x" }, "y"); v.Save(); }
        var bytes = File.ReadAllBytes(VaultPath);
        bytes[offset < 0 ? bytes.Length + offset : offset] ^= 0x01;
        File.WriteAllBytes(VaultPath, bytes);
        Assert.ThrowsAny<Exception>(() => Vault.Open(VaultPath, "pw", _key));
    }

    [Fact]
    public void Downgraded_kdf_header_is_refused()
    {
        Vault.Create(VaultPath, "pw", _key, Fast).Dispose();
        var bytes = File.ReadAllBytes(VaultPath);
        BitConverter.GetBytes(8).CopyTo(bytes, 6); // memory 8 KiB
        File.WriteAllBytes(VaultPath, bytes);
        Assert.Throws<InvalidDataException>(() => Vault.Open(VaultPath, "pw", _key));
    }

    [Fact]
    public void Changing_credentials_keeps_entries()
    {
        var newKey = KeyFile.Generate();
        using (var v = Vault.Create(VaultPath, "old", _key, Fast))
        {
            v.Add(new Entry { Title = "a" }, "p1");
            v.ChangeCredentials("new", newKey);
        }
        Assert.Throws<WrongCredentialsException>(() => Vault.Open(VaultPath, "old", _key));
        using var again = Vault.Open(VaultPath, "new", newKey);
        Assert.Equal("p1", again.RevealPassword(again.Entries[0]));
    }

    [Fact]
    public void Swapped_secret_between_entries_is_rejected()
    {
        using var v = Vault.Create(VaultPath, "pw", _key, Fast);
        var a = v.Add(new Entry { Title = "a" }, "pa");
        var b = v.Add(new Entry { Title = "b" }, "pb");
        b.SealedPassword = a.SealedPassword;
        Assert.ThrowsAny<CryptographicException>(() => v.RevealPassword(b));
    }

    [Fact]
    public void Saves_keep_rotating_backups()
    {
        using var v = Vault.Create(VaultPath, "pw", _key, Fast);
        for (int i = 0; i < 7; i++) v.Save();
        Assert.True(File.Exists(VaultPath + ".bak5"));
        Assert.False(File.Exists(VaultPath + ".bak6"));
        Assert.False(File.Exists(VaultPath + ".tmp"));
    }

    [Fact]
    public void Locked_vault_refuses_access()
    {
        var v = Vault.Create(VaultPath, "pw", _key, Fast);
        var e = v.Add(new Entry(), "x");
        v.Lock();
        Assert.Throws<ObjectDisposedException>(() => v.RevealPassword(e));
        Assert.Empty(v.Entries);
    }

    [Fact]
    public void Generator_uses_every_set_and_length()
    {
        for (int i = 0; i < 200; i++)
        {
            var p = PasswordGenerator.Generate(16);
            Assert.Equal(16, p.Length);
            Assert.Contains(p, char.IsDigit);
            Assert.Contains(p, char.IsUpper);
        }
    }

    [Fact]
    public void Key_file_roundtrip_and_rejects_other_files()
    {
        string p = Path.Combine(_dir, "k.bkey");
        KeyFile.Write(p, _key);
        Assert.Equal(_key, KeyFile.Read(p));
        File.WriteAllText(p, "nope");
        Assert.Throws<InvalidDataException>(() => KeyFile.Read(p));
    }

    private static byte[] Fill(int n, byte b) => Enumerable.Repeat(b, n).ToArray();
}
