namespace Sesame.Core.Vault;

/// <summary>
/// One login. Searchable fields are plain inside the (encrypted) vault body;
/// the password and notes are sealed again with a per-entry key and only opened on demand.
/// </summary>
public sealed class Entry
{
    public Guid Id { get; init; } = Guid.NewGuid();
    /// <summary>What this record holds. Older vaults have none, which reads as a login.</summary>
    public EntryKind Kind { get; set; } = EntryKind.Login;
    /// <summary>A plain extra field: a card's expiry, an ID's valid-until date.</summary>
    public string Extra { get; set; } = "";
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public string Username { get; set; } = "";
    public List<string> Tags { get; set; } = [];
    public bool Favorite { get; set; }
    /// <summary>Asks for Windows Hello on every use.</summary>
    public bool Critical { get; set; }
    public DateTimeOffset Created { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset Modified { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset PasswordChanged { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Last copied or filled, so the logins you use come first.</summary>
    public DateTimeOffset? LastUsed { get; set; }

    public byte[] SealedPassword { get; set; } = [];
    public byte[] SealedNotes { get; set; } = [];
    /// <summary>Two-factor secret (otpauth link or Base32), sealed like the password. Empty when none.</summary>
    public byte[] SealedTotp { get; set; } = [];
    /// <summary>A short secret beside the main one, such as a card's CVV. Empty when none.</summary>
    public byte[] SealedPin { get; set; } = [];

    /// <summary>The last few passwords, newest first, still sealed. Kept so a botched change on a site loses nothing.</summary>
    public List<PasswordVersion> History { get; set; } = [];

    /// <summary>Set when moved to the trash; the entry is purged 30 days later.</summary>
    public DateTimeOffset? Deleted { get; set; }
}

/// <summary>A previous password and when it stopped being the current one.</summary>
public sealed class PasswordVersion
{
    public byte[] Sealed { get; set; } = [];
    public DateTimeOffset Until { get; set; }
}

public enum EntryKind { Login, Note, Card, Wifi, Identity }
