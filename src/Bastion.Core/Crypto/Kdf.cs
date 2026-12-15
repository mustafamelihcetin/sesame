using System.Security.Cryptography;
using Konscious.Security.Cryptography;

namespace Bastion.Core.Crypto;

/// <summary>Argon2id cost settings; stored in the vault header.</summary>
public sealed record KdfParams(int MemoryKiB, int Iterations, int Parallelism)
{
    /// <summary>Default for new vaults: 1 GiB, 3 passes, 4 lanes (~1 s on a desktop).</summary>
    public static KdfParams Default { get; } = new(1024 * 1024, 3, 4);

    internal void Validate()
    {
        // Floors keep a crafted header from downgrading the cost; ceilings keep it from exhausting RAM.
        if (MemoryKiB is < 19 * 1024 or > 4 * 1024 * 1024 || Iterations is < 1 or > 64 || Parallelism is < 1 or > 64)
            throw new InvalidDataException("Unsupported key derivation settings.");
    }
}

public static class Kdf
{
    public const int KeySize = 32;
    public const int SaltSize = 32;

    /// <summary>
    /// Master key = HKDF-SHA256( Argon2id(password, salt) || keyFile ).
    /// The key file adds 256 random bits, so a stolen vault cannot be brute-forced on the password alone.
    /// </summary>
    public static byte[] DeriveMasterKey(ReadOnlySpan<byte> password, ReadOnlySpan<byte> keyFile, ReadOnlySpan<byte> salt, KdfParams p)
    {
        p.Validate();
        if (keyFile.Length != KeyFile.Size) throw new ArgumentException("Key file has the wrong size.", nameof(keyFile));

        byte[] pwd = password.ToArray();
        byte[] stretched = Argon2id(pwd, salt.ToArray(), p, KeySize);
        byte[] ikm = new byte[stretched.Length + keyFile.Length];
        try
        {
            stretched.CopyTo(ikm, 0);
            keyFile.CopyTo(ikm.AsSpan(stretched.Length));
            return HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, KeySize, salt.ToArray(), "bastion/master/v1"u8.ToArray());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pwd);
            CryptographicOperations.ZeroMemory(stretched);
            CryptographicOperations.ZeroMemory(ikm);
        }
    }

    internal static byte[] Argon2id(byte[] password, byte[] salt, KdfParams p, int length,
        byte[]? secret = null, byte[]? associatedData = null)
    {
        using var a = new Argon2id(password)
        {
            Salt = salt,
            MemorySize = p.MemoryKiB,
            Iterations = p.Iterations,
            DegreeOfParallelism = p.Parallelism,
            KnownSecret = secret,
            AssociatedData = associatedData,
        };
        return a.GetBytes(length);
    }

    /// <summary>Per-entry key, so a single revealed entry never exposes the others.</summary>
    public static byte[] EntryKey(ReadOnlySpan<byte> vaultKey, Guid entryId) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, vaultKey.ToArray(), KeySize, entryId.ToByteArray(), "bastion/entry/v1"u8.ToArray());
}
