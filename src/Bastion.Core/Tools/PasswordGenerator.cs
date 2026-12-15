using System.Security.Cryptography;

namespace Bastion.Core.Tools;

public static class PasswordGenerator
{
    private const string Lower = "abcdefghijkmnopqrstuvwxyz";
    private const string Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
    private const string Digits = "23456789";
    private const string Symbols = "!@#$%^&*()-_=+[]{};:,.?";

    /// <summary>Uniform random characters; at least one from every chosen set. Look-alikes (l, I, O, 0, 1) are left out.</summary>
    public static string Generate(int length = 20, bool symbols = true)
    {
        if (length is < 8 or > 128) throw new ArgumentOutOfRangeException(nameof(length));
        string[] sets = symbols ? [Lower, Upper, Digits, Symbols] : [Lower, Upper, Digits];
        string all = string.Concat(sets);
        while (true)
        {
            var c = new char[length];
            for (int i = 0; i < length; i++) c[i] = all[RandomNumberGenerator.GetInt32(all.Length)];
            if (sets.All(s => c.Any(s.Contains))) return new string(c);
        }
    }
}
