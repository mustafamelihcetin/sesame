using System.Security.Cryptography;
using System.Text;
using Sesame.Core.Vault;

namespace Sesame.Core.Tools;

[Flags]
public enum Issue { None = 0, Weak = 1, Reused = 2, Old = 4 }

public sealed record HealthReport(IReadOnlyDictionary<Guid, Issue> Issues)
{
    public int Count(Issue i) => Issues.Values.Count(v => v.HasFlag(i));
    public Issue Of(Entry e) => Issues.TryGetValue(e.Id, out var i) ? i : Issue.None;
}

/// <summary>Weak, reused and old passwords. Computed locally; plain passwords are compared only as keyed hashes.</summary>
public static class Health
{
    public static readonly TimeSpan OldAfter = TimeSpan.FromDays(365);

    private static readonly HashSet<string> Common = new(StringComparer.OrdinalIgnoreCase)
    {
        "123456", "123456789", "12345678", "password", "qwerty", "123123", "111111", "1234567890", "1234567", "qwerty123",
        "000000", "1q2w3e", "aa12345678", "abc123", "password1", "1234", "qwertyuiop", "123321", "password123", "iloveyou",
        "sifre", "şifre", "sifre123", "parola", "parola123", "galatasaray", "fenerbahce", "besiktas", "trabzonspor", "türkiye", "turkiye",
    };

    public static HealthReport Analyze(Vault.Vault vault, DateTimeOffset? now = null)
    {
        var at = now ?? DateTimeOffset.UtcNow;
        byte[] hashKey = RandomNumberGenerator.GetBytes(32); // per-run, so the hashes are useless later
        var issues = new Dictionary<Guid, Issue>();
        var byHash = new Dictionary<string, List<Guid>>();
        try
        {
            foreach (var e in vault.Entries.Where(x => x.Kind == Vault.EntryKind.Login))
            {
                string pwd = vault.RevealPassword(e);
                var issue = Issue.None;
                if (pwd.Length > 0 && IsWeak(pwd)) issue |= Issue.Weak;
                if (at - e.PasswordChanged > OldAfter) issue |= Issue.Old;
                issues[e.Id] = issue;
                if (pwd.Length == 0) continue;
                string h = Convert.ToHexString(HMACSHA256.HashData(hashKey, Encoding.UTF8.GetBytes(pwd)));
                if (!byHash.TryGetValue(h, out var ids)) byHash[h] = ids = [];
                ids.Add(e.Id);
            }
        }
        finally { CryptographicOperations.ZeroMemory(hashKey); }
        foreach (var ids in byHash.Values.Where(l => l.Count > 1))
            foreach (var id in ids) issues[id] |= Issue.Reused;
        return new HealthReport(issues);
    }

    private static readonly Lazy<HashSet<string>> Leaked = new(() =>
    {
        var set = new HashSet<string>(Common, StringComparer.OrdinalIgnoreCase);
        using var st = typeof(Health).Assembly.GetManifestResourceStream("common-passwords.txt");
        if (st is null) return set;
        using var r = new StreamReader(st);
        while (r.ReadLine() is { } line) if (line.Length > 0) set.Add(line);
        return set;
    });

    /// <summary>On a list of the most used passwords, as is or with digits and symbols tacked on ("Password123!").</summary>
    public static bool IsCommon(string pwd)
    {
        if (Leaked.Value.Contains(pwd)) return true;
        int n = pwd.Length;
        while (n > 0 && !char.IsLetter(pwd[n - 1])) n--;
        string core = pwd[..n];
        return core.Length >= 4 && core.Length < pwd.Length && Leaked.Value.Contains(core);
    }

    /// <summary>Short, common, or built from too few kinds of characters.</summary>
    public static bool IsWeak(string pwd)
    {
        if (pwd.Length < 10 || IsCommon(pwd)) return true;
        int kinds = (pwd.Any(char.IsLower) ? 1 : 0) + (pwd.Any(char.IsUpper) ? 1 : 0) + (pwd.Any(char.IsDigit) ? 1 : 0)
                  + (pwd.Any(c => !char.IsLetterOrDigit(c)) ? 1 : 0);
        if (pwd.Length >= 16) return false; // long passphrases are strong even with one kind
        return kinds < 3 || pwd.Distinct().Count() < 6;
    }
}
