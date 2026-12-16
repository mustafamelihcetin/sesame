using System.IO;
using System.Text.Json;

namespace Sesame;

/// <summary>Non-secret preferences next to the vault.</summary>
internal sealed class Settings
{
    public List<string> TrustedOrigins { get; set; } = [];
    public DateTimeOffset LastPasswordUnlock { get; set; }
    public DateTimeOffset? LastBackup { get; set; }
    /// <summary>The USB stick chosen for automatic backups, known by a marker file on it. Null when off.</summary>
    public string? UsbBackupId { get; set; }
    /// <summary>One health score per day (yyyy-MM-dd → 0–100), the last 90 days, to show progress.</summary>
    public SortedDictionary<string, int> ScoreHistory { get; set; } = [];

    private static string File(string dir) => Path.Combine(dir, "settings.json");

    public static Settings Load(string dir)
    {
        try { return JsonSerializer.Deserialize<Settings>(System.IO.File.ReadAllText(File(dir))) ?? new(); }
        catch { return new(); }
    }

    public void Save(string dir)
    {
        Directory.CreateDirectory(dir);
        System.IO.File.WriteAllText(File(dir), JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
