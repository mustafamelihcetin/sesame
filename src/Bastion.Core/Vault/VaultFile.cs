using System.Buffers.Binary;
using Bastion.Core.Crypto;

namespace Bastion.Core.Vault;

/// <summary>
/// On-disk layout (little-endian):
///   "BSTN" | version u16 | memKiB i32 | iterations i32 | parallelism i32 | salt[32]   ← header (authenticated)
///   wrappedVaultKey[60]   AES-GCM(masterKey, vaultKey, aad = header)
///   body[...]             AES-GCM(vaultKey, json, aad = header | wrappedVaultKey)
/// </summary>
internal sealed record VaultFile(KdfParams Kdf, byte[] Salt, byte[] WrappedKey, byte[] Body)
{
    public const ushort Version = 1;
    private static ReadOnlySpan<byte> Magic => "BSTN"u8;
    public const int HeaderSize = 4 + 2 + 12 + Crypto.Kdf.SaltSize;
    public const int WrappedKeySize = Crypto.Kdf.KeySize + Aead.Overhead;

    public byte[] Header()
    {
        var h = new byte[HeaderSize];
        Magic.CopyTo(h);
        BinaryPrimitives.WriteUInt16LittleEndian(h.AsSpan(4), Version);
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(6), Kdf.MemoryKiB);
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(10), Kdf.Iterations);
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(14), Kdf.Parallelism);
        Salt.CopyTo(h, 18);
        return h;
    }

    public byte[] BodyAad() => [.. Header(), .. WrappedKey];

    public byte[] ToBytes() => [.. Header(), .. WrappedKey, .. Body];

    public static VaultFile Parse(byte[] data)
    {
        if (data.Length < HeaderSize + WrappedKeySize + Aead.Overhead || !data.AsSpan(0, 4).SequenceEqual(Magic))
            throw new InvalidDataException("This is not a Bastion vault.");
        if (BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(4)) != Version)
            throw new InvalidDataException("This vault was made by a newer Bastion.");
        var kdf = new KdfParams(
            BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(6)),
            BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(10)),
            BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(14)));
        kdf.Validate();
        return new VaultFile(kdf,
            data.AsSpan(18, Crypto.Kdf.SaltSize).ToArray(),
            data.AsSpan(HeaderSize, WrappedKeySize).ToArray(),
            data.AsSpan(HeaderSize + WrappedKeySize).ToArray());
    }

    /// <summary>Write to a temp file, flush to disk, keep 5 rotating backups, then swap in atomically.</summary>
    public static void WriteAtomic(string path, byte[] bytes, int backups = 5)
    {
        string tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(bytes);
            fs.Flush(flushToDisk: true);
        }
        if (File.Exists(path))
        {
            for (int i = backups; i > 1; i--)
            {
                string older = $"{path}.bak{i - 1}";
                if (File.Exists(older)) File.Move(older, $"{path}.bak{i}", overwrite: true);
            }
            File.Replace(tmp, path, backups > 0 ? path + ".bak1" : null);
        }
        else File.Move(tmp, path);
    }
}
