using System.Buffers.Binary;

namespace Bastion.Core.Bridge;

/// <summary>Chrome native messaging framing: a 4-byte little-endian length, then UTF-8 JSON.</summary>
public static class NativeMessaging
{
    public const int MaxIncoming = 64 * 1024;      // our requests are tiny; refuse anything larger
    public const int MaxOutgoing = 1024 * 1024;    // Chrome's limit for host → browser

    /// <summary>Null at end of stream.</summary>
    public static byte[]? Read(Stream s)
    {
        Span<byte> len = stackalloc byte[4];
        if (!ReadExactly(s, len)) return null;
        int n = BinaryPrimitives.ReadInt32LittleEndian(len);
        if (n is < 0 or > MaxIncoming) throw new InvalidDataException("Message too large.");
        var buf = new byte[n];
        if (!ReadExactly(s, buf)) return null;
        return buf;
    }

    public static void Write(Stream s, ReadOnlySpan<byte> json)
    {
        if (json.Length > MaxOutgoing) throw new InvalidDataException("Message too large.");
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(len, json.Length);
        s.Write(len);
        s.Write(json);
        s.Flush();
    }

    private static bool ReadExactly(Stream s, Span<byte> buf)
    {
        int got = 0;
        while (got < buf.Length)
        {
            int r = s.Read(buf[got..]);
            if (r == 0) return false;
            got += r;
        }
        return true;
    }
}
