namespace Bastion.Core.Vault;

/// <summary>
/// One login. Searchable fields are plain inside the (encrypted) vault body;
/// the password and notes are sealed again with a per-entry key and only opened on demand.
/// </summary>
public sealed class Entry
{
    public Guid Id { get; init; } = Guid.NewGuid();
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

    public byte[] SealedPassword { get; set; } = [];
    public byte[] SealedNotes { get; set; } = [];
}
