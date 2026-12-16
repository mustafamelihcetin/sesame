using System.Security.Cryptography;
using System.Text;
using Sesame.Core.Crypto;

namespace Sesame.Core.Vault;

/// <summary>
/// A printed recovery code that opens the vault when both the master password and the key file are lost.
/// The code (120 random bits) is never stored; only the vault key sealed under Argon2id(code) is,
/// so the recovery file is useless without the paper.
/// </summary>
public static class Recovery
{
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // no 0/O, 1/I
    private const int Groups = 6, GroupSize = 4; // 24 symbols × 5 bits = 120 bits
    private static readonly KdfParams Cost = new(64 * 1024, 3, 2);
    private const int SaltSize = 16;

    public static string NewCode()
    {
        var sb = new StringBuilder();
        for (int i = 0; i < Groups * GroupSize; i++)
        {
            if (i > 0 && i % GroupSize == 0) sb.Append('-');
            sb.Append(Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]);
        }
        return sb.ToString();
    }

    /// <summary>Upper-case; dashes, spaces and anything outside the alphabet dropped.</summary>
    public static string Normalize(string code) => new(code.ToUpperInvariant().Where(Alphabet.Contains).ToArray());

    public static byte[] Seal(Vault vault, string code)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] kek = Derive(code, salt);
        try { return [.. salt, .. vault.SealVaultKey(kek)]; }
        finally { CryptographicOperations.ZeroMemory(kek); }
    }

    /// <summary>Throws <see cref="WrongCredentialsException"/> for a wrong code.</summary>
    public static Vault Open(string vaultPath, byte[] blob, string code)
    {
        if (blob.Length <= SaltSize) throw new InvalidDataException("The recovery file is damaged.");
        byte[] kek = Derive(code, blob.AsSpan(0, SaltSize).ToArray());
        try { return Vault.OpenWithSealedKey(vaultPath, blob.AsSpan(SaltSize), kek); }
        finally { CryptographicOperations.ZeroMemory(kek); }
    }

    private static byte[] Derive(string code, byte[] salt)
    {
        byte[] pwd = Encoding.ASCII.GetBytes(Normalize(code));
        try { return Kdf.Argon2id(pwd, salt, Cost, Kdf.KeySize, associatedData: "sesame/recovery/v1"u8.ToArray()); }
        finally { CryptographicOperations.ZeroMemory(pwd); }
    }
}
