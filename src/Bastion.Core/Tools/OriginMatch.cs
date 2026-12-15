namespace Bastion.Core.Tools;

/// <summary>
/// Decides whether a saved login belongs to a page. Strict on purpose:
/// the page host must be the saved host or one of its subdomains, and the page must be HTTPS.
/// "bank.com.tr" matches "www.bank.com.tr" and "login.bank.com.tr", never "bank-login.com" or "bank.com.tr.evil.io".
/// </summary>
public static class OriginMatch
{
    /// <summary>Lower-case host without a leading "www.", or null when the text is not a usable web address.</summary>
    public static string? Host(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        url = url.Trim();
        if (!url.Contains("://")) url = "https://" + url;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("https" or "http") || u.Host.Length == 0) return null;
        string h = u.IdnHost.ToLowerInvariant().TrimEnd('.');
        return h.StartsWith("www.") ? h[4..] : h;
    }

    public static bool IsSecurePage(string pageUrl) =>
        Uri.TryCreate(pageUrl, UriKind.Absolute, out var u) && (u.Scheme == "https" || (u.Scheme == "http" && u.IsLoopback));

    public static bool Matches(string entryUrl, string pageUrl)
    {
        if (!IsSecurePage(pageUrl)) return false;
        string? saved = Host(entryUrl), page = Host(pageUrl);
        if (saved is null || page is null || !saved.Contains('.') && saved != "localhost") return false;
        return page == saved || page.EndsWith("." + saved, StringComparison.Ordinal);
    }
}
