using System.Security.Cryptography;

namespace Sesame.Core.Tools;

/// <summary>Two-factor codes (RFC 6238). Accepts an otpauth:// link or a bare Base32 secret.</summary>
public sealed record Totp(byte[] Secret, int Digits = 6, int Period = 30, string Algorithm = "SHA1")
{
    private const string B32 = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    /// <summary>Null when the text is neither a valid link nor a Base32 secret.</summary>
    public static Totp? Parse(string? text)
    {
        text = text?.Trim() ?? "";
        if (text.Length == 0) return null;
        if (text.StartsWith("otpauth://", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || !uri.Host.Equals("totp", StringComparison.OrdinalIgnoreCase)) return null;
            var q = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
                .GroupBy(p => p[0].ToLowerInvariant()).ToDictionary(g => g.Key, g => Uri.UnescapeDataString(g.First()[1]));
            if (!q.TryGetValue("secret", out var s) || Base32(s) is not { } sec) return null;
            int digits = q.TryGetValue("digits", out var d) && int.TryParse(d, out var di) ? di : 6;
            int period = q.TryGetValue("period", out var p) && int.TryParse(p, out var pe) ? pe : 30;
            string algo = q.TryGetValue("algorithm", out var a) ? a.ToUpperInvariant() : "SHA1";
            if (digits is < 6 or > 8 || period is < 10 or > 300 || algo is not ("SHA1" or "SHA256" or "SHA512")) return null;
            return new Totp(sec, digits, period, algo);
        }
        return Base32(text) is { } secret ? new Totp(secret) : null;
    }

    public string Code(DateTimeOffset now)
    {
        long counter = now.ToUnixTimeSeconds() / Period;
        Span<byte> msg = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(msg, counter);
        byte[] h = Algorithm switch
        {
            "SHA256" => HMACSHA256.HashData(Secret, msg),
            "SHA512" => HMACSHA512.HashData(Secret, msg),
            _ => HMACSHA1.HashData(Secret, msg),
        };
        int o = h[^1] & 0x0F;
        int bin = ((h[o] & 0x7F) << 24) | (h[o + 1] << 16) | (h[o + 2] << 8) | h[o + 3];
        return (bin % (int)Math.Pow(10, Digits)).ToString().PadLeft(Digits, '0');
    }

    public int SecondsLeft(DateTimeOffset now) => Period - (int)(now.ToUnixTimeSeconds() % Period);

    private static byte[]? Base32(string s)
    {
        s = new string(s.ToUpperInvariant().Where(c => c is not (' ' or '-' or '=')).ToArray());
        if (s.Length < 16 || s.Any(c => !B32.Contains(c))) return null; // at least 80 bits
        var bytes = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (char c in s)
        {
            buffer = (buffer << 5) | B32.IndexOf(c);
            bits += 5;
            if (bits >= 8) { bytes.Add((byte)(buffer >> (bits - 8))); bits -= 8; }
        }
        return [.. bytes];
    }
}
