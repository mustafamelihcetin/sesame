using System.Security.Cryptography;
using System.Text;

namespace Bastion.Core.Tools;

public sealed record ImportedLogin(string Title, string Url, string Username, string Password, string Notes);

/// <summary>Reads password exports from Chrome/Edge, Bitwarden, KeePass/KeePassXC, Firefox and 1Password (CSV).</summary>
public static class CsvImport
{
    private static readonly string[] TitleCols = ["name", "title", "login_name"];
    private static readonly string[] UrlCols = ["url", "login_uri", "website", "web site", "origin_url"];
    private static readonly string[] UserCols = ["username", "login_username", "user name", "login", "email"];
    private static readonly string[] PassCols = ["password", "login_password"];
    private static readonly string[] NoteCols = ["note", "notes", "comments", "extra"];

    public static List<ImportedLogin> Parse(string text)
    {
        var rows = ReadRows(text);
        if (rows.Count == 0) return [];
        var head = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
        int Col(string[] names) => names.Select(n => head.IndexOf(n)).FirstOrDefault(i => i >= 0, -1);
        int title = Col(TitleCols), url = Col(UrlCols), user = Col(UserCols), pass = Col(PassCols), note = Col(NoteCols);
        if (pass < 0) throw new InvalidDataException("No password column was found. Export your passwords as CSV and try again.");

        string Get(List<string> r, int i) => i >= 0 && i < r.Count ? r[i].Trim() : "";
        var result = new List<ImportedLogin>();
        foreach (var r in rows.Skip(1))
        {
            string pwd = pass < r.Count ? r[pass] : ""; // passwords keep their spaces
            string u = Get(r, url), name = Get(r, title);
            if (pwd.Length == 0 && Get(r, user).Length == 0) continue;
            if (name.Length == 0) name = OriginMatch.Host(u) ?? u;
            result.Add(new ImportedLogin(name, u, Get(r, user), pwd, Get(r, note)));
        }
        return result;
    }

    /// <summary>Adds logins that aren't in the vault yet (same site, username and password count as present).</summary>
    public static (int Added, int Skipped) AddTo(Vault.Vault vault, IEnumerable<ImportedLogin> logins)
    {
        int added = 0, skipped = 0;
        foreach (var l in logins)
        {
            string? host = OriginMatch.Host(l.Url);
            bool dup = vault.Entries.Any(e => OriginMatch.Host(e.Url) == host
                && string.Equals(e.Username, l.Username, StringComparison.OrdinalIgnoreCase) && vault.RevealPassword(e) == l.Password);
            if (dup) { skipped++; continue; }
            vault.Add(new Vault.Entry { Title = l.Title, Url = l.Url, Username = l.Username }, l.Password, l.Notes);
            added++;
        }
        return (added, skipped);
    }

    /// <summary>RFC 4180: quoted fields, doubled quotes, line breaks inside quotes.</summary>
    internal static List<List<string>> ReadRows(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else field.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { row.Add(field.ToString()); field.Clear(); }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(field.ToString()); field.Clear();
                if (row.Count > 1 || row[0].Length > 0) rows.Add(row);
                row = [];
            }
            else if (c != '﻿') field.Append(c);
        }
        row.Add(field.ToString());
        if (row.Count > 1 || row[0].Length > 0) rows.Add(row);
        return rows;
    }

    /// <summary>Overwrites the export with random bytes before deleting it, so the plain-text passwords don't linger.</summary>
    public static void ShredFile(string path)
    {
        var len = new FileInfo(path).Length;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None))
        {
            var buf = new byte[64 * 1024];
            for (long done = 0; done < len; done += buf.Length)
            {
                RandomNumberGenerator.Fill(buf);
                fs.Write(buf, 0, (int)Math.Min(buf.Length, len - done));
            }
            fs.Flush(flushToDisk: true);
        }
        File.Delete(path);
    }
}
