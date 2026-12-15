using System.Security.Cryptography;

namespace Bastion.Core.Crypto;

/// <summary>A 256-bit random secret kept on disk next to (or apart from) the vault.</summary>
public static class KeyFile
{
    public const int Size = 32;
    private static ReadOnlySpan<byte> Magic => "BKEY1\n"u8;

    public static byte[] Generate() => RandomNumberGenerator.GetBytes(Size);

    public static void Write(string path, ReadOnlySpan<byte> key)
    {
        var data = new byte[Magic.Length + Size];
        Magic.CopyTo(data);
        key.CopyTo(data.AsSpan(Magic.Length));
        File.WriteAllBytes(path, data);
        CryptographicOperations.ZeroMemory(data);
    }

    public static byte[] Read(string path)
    {
        var data = File.ReadAllBytes(path);
        try
        {
            if (data.Length != Magic.Length + Size || !data.AsSpan(0, Magic.Length).SequenceEqual(Magic))
                throw new InvalidDataException("This is not a Bastion key file.");
            return data.AsSpan(Magic.Length).ToArray();
        }
        finally { CryptographicOperations.ZeroMemory(data); }
    }
}
