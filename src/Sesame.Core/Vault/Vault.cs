using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sesame.Core.Crypto;

namespace Sesame.Core.Vault;

/// <summary>An unlocked vault. Dispose (or <see cref="Lock"/>) wipes the key from memory.</summary>
public sealed class Vault : IDisposable
{
    private readonly string _path;
    private VaultFile _file;
    private byte[] _vaultKey; // pinned, encrypted in memory (MemoryGuard), wiped on lock
    private readonly List<Entry> _entries;

    public const int HistoryLimit = 5;
    public static readonly TimeSpan TrashKeeps = TimeSpan.FromDays(30);

    /// <summary>Live logins (not in the trash).</summary>
    public IReadOnlyList<Entry> Entries => _entries.Where(e => e.Deleted is null).ToList();

    /// <summary>Logins in the trash, most recently deleted first.</summary>
    public IReadOnlyList<Entry> Trash => _entries.Where(e => e.Deleted is not null).OrderByDescending(e => e.Deleted).ToList();
    public string Path => _path;
    public bool IsLocked { get; private set; }

    private Vault(string path, VaultFile file, byte[] vaultKey, List<Entry> entries)
    {
        _path = path;
        _file = file;
        _vaultKey = vaultKey;
        MemoryGuard.Protect(_vaultKey);
        _entries = entries;
    }

    /// <summary>Runs with the plain vault key for as short a time as possible.</summary>
    private T WithKey<T>(Func<byte[], T> use)
    {
        byte[] k = MemoryGuard.Open(_vaultKey);
        try { return use(k); }
        finally { CryptographicOperations.ZeroMemory(k); }
    }

    public static Vault Create(string path, string password, ReadOnlySpan<byte> keyFile, KdfParams? kdf = null)
    {
        if (File.Exists(path)) throw new IOException("A vault already exists there.");
        kdf ??= KdfParams.Default;
        byte[] vaultKey = PinnedRandom(Kdf.KeySize);
        var file = Wrap(new VaultFile(kdf, RandomNumberGenerator.GetBytes(Kdf.SaltSize), [], []), vaultKey, password, keyFile);
        var v = new Vault(path, file, vaultKey, []);
        v.Save();
        return v;
    }

    /// <summary>Throws <see cref="WrongCredentialsException"/> for a wrong password or key file.</summary>
    public static Vault Open(string path, string password, ReadOnlySpan<byte> keyFile)
    {
        var file = VaultFile.Parse(File.ReadAllBytes(path));
        byte[] pwd = Encoding.UTF8.GetBytes(password);
        byte[] master = Kdf.DeriveMasterKey(pwd, keyFile, file.Salt, file.Kdf);
        CryptographicOperations.ZeroMemory(pwd);
        byte[] vaultKey = GC.AllocateUninitializedArray<byte>(Kdf.KeySize, pinned: true);
        try
        {
            Aead.Open(master, file.WrappedKey, file.Header()).CopyTo(vaultKey, 0);
        }
        catch (CryptographicException) { throw new WrongCredentialsException(); }
        finally { CryptographicOperations.ZeroMemory(master); }
        return OpenBody(path, file, vaultKey);
    }

    /// <summary>Seals the vault key for quick unlock (Windows Hello). The key itself never leaves this class unsealed.</summary>
    public byte[] SealVaultKey(ReadOnlySpan<byte> wrappingKey)
    {
        EnsureOpen();
        byte[] wk = wrappingKey.ToArray();
        try { return WithKey(k => Aead.Seal(wk, k, QuickUnlockAad)); }
        finally { CryptographicOperations.ZeroMemory(wk); }
    }

    /// <summary>Opens with a vault key sealed by <see cref="SealVaultKey"/>.</summary>
    public static Vault OpenWithSealedKey(string path, ReadOnlySpan<byte> sealedKey, ReadOnlySpan<byte> wrappingKey)
    {
        var file = VaultFile.Parse(File.ReadAllBytes(path));
        byte[] vaultKey = GC.AllocateUninitializedArray<byte>(Kdf.KeySize, pinned: true);
        byte[]? plain = null;
        try
        {
            plain = Aead.Open(wrappingKey, sealedKey, QuickUnlockAad);
            if (plain.Length != Kdf.KeySize) throw new CryptographicException();
            plain.CopyTo(vaultKey, 0);
        }
        catch (CryptographicException) { throw new WrongCredentialsException(); }
        finally { if (plain is not null) CryptographicOperations.ZeroMemory(plain); }
        return OpenBody(path, file, vaultKey);
    }

    private static ReadOnlySpan<byte> QuickUnlockAad => "sesame/quick-unlock/v1"u8;

    private static Vault OpenBody(string path, VaultFile file, byte[] vaultKey)
    {
        byte[] json;
        try { json = Aead.Open(vaultKey, file.Body, file.BodyAad()); }
        catch (CryptographicException) { throw new InvalidDataException("The vault file is damaged or was changed outside Sesame."); }
        var entries = JsonSerializer.Deserialize<List<Entry>>(json) ?? [];
        // The trash empties itself after 30 days.
        entries.RemoveAll(e => e.Deleted is { } d && DateTimeOffset.UtcNow - d > TrashKeeps);
        CryptographicOperations.ZeroMemory(json);
        return new Vault(path, file, vaultKey, entries);
    }

    public Entry Add(Entry e, string password, string notes = "")
    {
        EnsureOpen();
        SetSecrets(e, password, notes);
        _entries.Add(e);
        return e;
    }

    public void Update(Entry e, string? newPassword = null, string? newNotes = null)
    {
        EnsureOpen();
        if (!_entries.Contains(e)) throw new ArgumentException("Entry is not in this vault.", nameof(e));
        if (newPassword is not null && newPassword != RevealPassword(e))
        {
            // Keep the old one (still sealed with this entry's key), newest first.
            if (e.SealedPassword.Length > 0)
            {
                e.History.Insert(0, new PasswordVersion { Sealed = e.SealedPassword, Until = DateTimeOffset.UtcNow });
                if (e.History.Count > HistoryLimit) e.History.RemoveRange(HistoryLimit, e.History.Count - HistoryLimit);
            }
            e.PasswordChanged = DateTimeOffset.UtcNow;
        }
        SetSecrets(e, newPassword ?? RevealPassword(e), newNotes ?? RevealNotes(e));
        e.Modified = DateTimeOffset.UtcNow;
    }

    /// <summary>Moves a login to the trash. Nothing is lost until it is purged.</summary>
    public bool Remove(Entry e) { EnsureOpen(); if (!_entries.Contains(e)) return false; e.Deleted = DateTimeOffset.UtcNow; return true; }

    public void Restore(Entry e) { EnsureOpen(); e.Deleted = null; }

    /// <summary>Deletes for good. Only from the trash.</summary>
    public bool Purge(Entry e) { EnsureOpen(); return e.Deleted is not null && _entries.Remove(e); }

    /// <summary>Sets or clears (empty) the two-factor secret. Throws for text that isn't a valid secret.</summary>
    public void SetTotp(Entry e, string secret)
    {
        EnsureOpen();
        secret = secret.Trim();
        if (secret.Length > 0 && Tools.Totp.Parse(secret) is null) throw new FormatException("Not a valid two-factor key.");
        e.SealedTotp = secret.Length == 0 ? [] : Seal(e, secret, "totp");
        e.Modified = DateTimeOffset.UtcNow;
    }

    public void SetPin(Entry e, string pin)
    {
        EnsureOpen();
        e.SealedPin = pin.Length == 0 ? [] : Seal(e, pin, "pin");
        e.Modified = DateTimeOffset.UtcNow;
    }

    public string RevealPin(Entry e) => e.SealedPin.Length == 0 ? "" : Reveal(e, e.SealedPin, "pin");

    public string RevealTotp(Entry e) => e.SealedTotp.Length == 0 ? "" : Reveal(e, e.SealedTotp, "totp");

    public string RevealHistory(Entry e, PasswordVersion v) => Reveal(e, v.Sealed, "password");

    public string RevealPassword(Entry e) => Reveal(e, e.SealedPassword, "password");
    public string RevealNotes(Entry e) => e.SealedNotes.Length == 0 ? "" : Reveal(e, e.SealedNotes, "notes");

    public void Save()
    {
        EnsureOpen();
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(_entries);
        _file = _file with { Body = WithKey(k => Aead.Seal(k, json, _file.BodyAad())) };
        CryptographicOperations.ZeroMemory(json);
        VaultFile.WriteAtomic(_path, _file.ToBytes());
    }

    /// <summary>Re-wraps the vault key only; entries are untouched. Saves immediately.</summary>
    public void ChangeCredentials(string newPassword, ReadOnlySpan<byte> newKeyFile, KdfParams? kdf = null)
    {
        EnsureOpen();
        var fresh = _file with { Kdf = kdf ?? _file.Kdf, Salt = RandomNumberGenerator.GetBytes(Kdf.SaltSize) };
        byte[] nk = newKeyFile.ToArray();
        try { _file = WithKey(k => Wrap(fresh, k, newPassword, nk)); }
        finally { CryptographicOperations.ZeroMemory(nk); }
        Save();
    }

    public void Lock()
    {
        if (IsLocked) return;
        CryptographicOperations.ZeroMemory(_vaultKey);
        _entries.Clear();
        IsLocked = true;
    }

    public void Dispose() => Lock();

    private static VaultFile Wrap(VaultFile file, byte[] vaultKey, string password, ReadOnlySpan<byte> keyFile)
    {
        byte[] pwd = Encoding.UTF8.GetBytes(password);
        byte[] master = Kdf.DeriveMasterKey(pwd, keyFile, file.Salt, file.Kdf);
        CryptographicOperations.ZeroMemory(pwd);
        try { return file with { WrappedKey = Aead.Seal(master, vaultKey, file.Header()) }; }
        finally { CryptographicOperations.ZeroMemory(master); }
    }

    private void SetSecrets(Entry e, string password, string notes)
    {
        e.SealedPassword = Seal(e, password, "password");
        e.SealedNotes = notes.Length == 0 ? [] : Seal(e, notes, "notes");
    }

    private byte[] Seal(Entry e, string value, string field)
    {
        byte[] key = WithKey(k => Kdf.EntryKey(k, e.Id));
        byte[] plain = Encoding.UTF8.GetBytes(value);
        try { return Aead.Seal(key, plain, Aad(e, field)); }
        finally { CryptographicOperations.ZeroMemory(key); CryptographicOperations.ZeroMemory(plain); }
    }

    private string Reveal(Entry e, byte[] sealedValue, string field)
    {
        EnsureOpen();
        byte[] key = WithKey(k => Kdf.EntryKey(k, e.Id));
        byte[]? plain = null;
        try
        {
            plain = Aead.Open(key, sealedValue, Aad(e, field));
            return Encoding.UTF8.GetString(plain);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            if (plain is not null) CryptographicOperations.ZeroMemory(plain);
        }
    }

    // Binds a sealed value to its entry and field, so values cannot be swapped between entries.
    private static byte[] Aad(Entry e, string field) => [.. e.Id.ToByteArray(), .. Encoding.ASCII.GetBytes(field)];

    private static byte[] PinnedRandom(int size)
    {
        var b = GC.AllocateUninitializedArray<byte>(size, pinned: true);
        RandomNumberGenerator.Fill(b);
        return b;
    }

    private void EnsureOpen() => ObjectDisposedException.ThrowIf(IsLocked, this);
}

public sealed class WrongCredentialsException() : Exception("The password or key file is not correct.");
