using System.Text.Json;
using System.Text.Json.Nodes;
using Sesame.Core.Tools;
using Sesame.Core.Vault;

namespace Sesame.Core.Bridge;

/// <summary>What the browser bridge needs from the app: the open vault and the user's say-so.</summary>
public interface IBridgeHost
{
    Vault.Vault? Vault { get; }
    /// <summary>Brings Sesame to the front, e.g. so the user can unlock it.</summary>
    void ShowWindow();
    /// <summary>Windows Hello (or equivalent) for entries marked critical.</summary>
    Task<bool> ConfirmCriticalAsync(Entry e);
    /// <summary>Asks before a page's login is stored or changed.</summary>
    Task<bool> ConfirmSaveAsync(string host, string username, bool update);
    void VaultChanged();
}

/// <summary>
/// Requests from the Chrome extension. Passwords leave only for an entry that matches the page,
/// on an explicit fill, and never in a list.
/// </summary>
public sealed class BridgeService(IBridgeHost host)
{
    public async Task<JsonObject> HandleAsync(JsonObject req)
    {
        string type = (string?)req["type"] ?? "";
        if (type == "ping") return new() { ["ok"] = true, ["locked"] = host.Vault is null };

        var vault = host.Vault;
        if (vault is null)
        {
            if (type is "query" or "show") host.ShowWindow();
            return new() { ["ok"] = false, ["locked"] = true };
        }

        string url = (string?)req["url"] ?? "";
        switch (type)
        {
            case "show":
                host.ShowWindow();
                return new() { ["ok"] = true };

            case "query":
            {
                if (!OriginMatch.IsSecurePage(url)) return new() { ["ok"] = true, ["insecure"] = true, ["logins"] = new JsonArray() };
                var list = new JsonArray();
                foreach (var e in Matching(vault, url))
                    list.Add(new JsonObject { ["id"] = e.Id.ToString(), ["title"] = e.Title, ["username"] = e.Username, ["critical"] = e.Critical });
                return new() { ["ok"] = true, ["logins"] = list };
            }

            case "fill":
            {
                var e = Guid.TryParse((string?)req["id"], out var id) ? vault.Entries.FirstOrDefault(x => x.Id == id && x.Kind == EntryKind.Login) : null;
                // Re-checked here: the extension's word is never enough.
                if (e is null || !OriginMatch.Matches(e.Url, url)) return Error("notForThisSite");
                if (e.Critical && !await host.ConfirmCriticalAsync(e)) return Error("declined");
                if (host.Vault != vault || vault.IsLocked) return Error("locked");
                e.LastUsed = DateTimeOffset.UtcNow;
                try { vault.Save(); } catch { /* ordering is a nicety; the fill still works */ }
                return new() { ["ok"] = true, ["username"] = e.Username, ["password"] = vault.RevealPassword(e) };
            }

            case "save":
            {
                string user = ((string?)req["username"] ?? "").Trim();
                string pwd = (string?)req["password"] ?? "";
                string? pageHost = OriginMatch.Host(url);
                if (!OriginMatch.IsSecurePage(url) || pageHost is null) return Error("insecure");
                if (pwd.Length == 0 || pwd.Length > 1024 || user.Length > 512) return Error("nothingToSave");
                var existing = Matching(vault, url).FirstOrDefault(e => string.Equals(e.Username, user, StringComparison.OrdinalIgnoreCase));
                if (!await host.ConfirmSaveAsync(pageHost, user, existing is not null)) return Error("declined");
                if (host.Vault != vault || vault.IsLocked) return Error("locked");
                if (existing is not null) vault.Update(existing, pwd);
                else
                {
                    var origin = new Uri(url).GetLeftPart(UriPartial.Authority);
                    vault.Add(new Entry { Title = pageHost, Url = origin, Username = user }, pwd);
                }
                vault.Save();
                host.VaultChanged();
                return new() { ["ok"] = true, ["updated"] = existing is not null };
            }

            case "generate":
                return new() { ["ok"] = true, ["password"] = PasswordGenerator.Generate() };

            default:
                return Error("unknown");
        }
    }

    public async Task<byte[]> HandleAsync(byte[] json)
    {
        JsonObject resp;
        try { resp = JsonNode.Parse(json) is JsonObject req ? await HandleAsync(req) : Error("badRequest"); }
        catch (JsonException) { resp = Error("badRequest"); }
        return JsonSerializer.SerializeToUtf8Bytes(resp);
    }

    private static IEnumerable<Entry> Matching(Vault.Vault v, string url) =>
        v.Entries.Where(e => e.Kind == EntryKind.Login && OriginMatch.Matches(e.Url, url)).OrderByDescending(e => e.Favorite).ThenByDescending(e => e.LastUsed ?? DateTimeOffset.MinValue).ThenBy(e => e.Title);

    private static JsonObject Error(string code) => new() { ["ok"] = false, ["error"] = code };
}
