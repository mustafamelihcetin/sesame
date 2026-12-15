using System.Security.Cryptography;

namespace Bastion.Core.Crypto;

/// <summary>AES-256-GCM with a fresh random nonce per call. Output: nonce(12) | ciphertext | tag(16).</summary>
public static class Aead
{
    public const int NonceSize = 12;
    public const int TagSize = 16;
    public const int Overhead = NonceSize + TagSize;

    public static byte[] Seal(ReadOnlySpan<byte> key, ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> aad)
    {
        var output = new byte[Overhead + plaintext.Length];
        var nonce = output.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var gcm = new AesGcm(key, TagSize);
        gcm.Encrypt(nonce, plaintext, output.AsSpan(NonceSize, plaintext.Length), output.AsSpan(NonceSize + plaintext.Length), aad);
        return output;
    }

    /// <summary>Throws <see cref="CryptographicException"/> on a wrong key or any tampering.</summary>
    public static byte[] Open(ReadOnlySpan<byte> key, ReadOnlySpan<byte> sealedData, ReadOnlySpan<byte> aad)
    {
        if (sealedData.Length < Overhead) throw new CryptographicException("Data is too short.");
        int len = sealedData.Length - Overhead;
        var plaintext = new byte[len];
        using var gcm = new AesGcm(key, TagSize);
        gcm.Decrypt(sealedData[..NonceSize], sealedData.Slice(NonceSize, len), sealedData[(NonceSize + len)..], plaintext, aad);
        return plaintext;
    }
}
