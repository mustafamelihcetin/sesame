using System.Security.Cryptography;

namespace Sesame.Core.Tools;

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

    private static readonly Dictionary<string, string[]> Lists = [];

    private static string[] WordList(string lang)
    {
        lock (Lists)
        {
            if (Lists.TryGetValue(lang, out var w)) return w;
            using var st = typeof(PasswordGenerator).Assembly.GetManifestResourceStream($"words-{lang}.txt")
                           ?? throw new InvalidOperationException("Word list missing.");
            using var r = new StreamReader(st);
            return Lists[lang] = r.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }
    }

    /// <summary>Random words, easy to read and type ("Deniz-Kalem-Bulut-Ayva-Kedi7"). lang is "en" or "tr".</summary>
    public static string Words(int count = 5, string lang = "en")
    {
        if (count is < 3 or > 10) throw new ArgumentOutOfRangeException(nameof(count));
        var list = WordList(lang == "tr" ? "tr" : "en");
        var words = new string[count];
        for (int i = 0; i < count; i++)
        {
            string w = list[RandomNumberGenerator.GetInt32(list.Length)];
            words[i] = char.ToUpperInvariant(w[0]) + w[1..];
        }
        int d = RandomNumberGenerator.GetInt32(count);
        words[d] += Digits[RandomNumberGenerator.GetInt32(Digits.Length)];
        return string.Join('-', words);
    }
}
