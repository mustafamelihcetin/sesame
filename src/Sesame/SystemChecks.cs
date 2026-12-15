using System.IO;
using System.Diagnostics;
using System.Security.Claims;
using System.Security.Principal;
using Microsoft.Win32;

namespace Sesame;

/// <summary>One-time Windows hardening that keeps malware away from the vault (plan §2a).</summary>
internal static class SystemChecks
{
    public const string FirewallRule = "Sesame - no network";

    public static bool DailyAccountIsAdmin()
    {
        using var id = WindowsIdentity.GetCurrent();
        const string admins = "S-1-5-32-544";
        // Under UAC the group shows up as deny-only; it still means the account is an administrator.
        return id.Groups?.Any(g => g.Value == admins) == true
            || id.Claims.Any(c => c.Type == ClaimTypes.DenyOnlySid && c.Value == admins);
    }

    public static bool MemoryIntegrityOn() =>
        Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", 0) is int v && v == 1;

    /// <summary>1 = on, 2 = evaluation, 0 = off.</summary>
    public static int SmartAppControl() =>
        Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\CI\Policy", "VerifiedAndReputablePolicyState", 0) is int v ? v : 0;

    public static bool FirewallRuleExists()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("netsh", $"advfirewall firewall show rule name=\"{FirewallRule}\"")
            { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
            p.StandardOutput.ReadToEnd();
            p.WaitForExit(5000);
            return p.ExitCode == 0;
        }
        catch { return false; }
    }

    /// <summary>Asks for admin once (UAC) and blocks every outgoing connection from Sesame.exe.</summary>
    public static bool AddFirewallRule()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("netsh",
                $"advfirewall firewall add rule name=\"{FirewallRule}\" dir=out action=block program=\"{Environment.ProcessPath}\" enable=yes")
            { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden })!;
            p.WaitForExit(15000);
            return p.ExitCode == 0;
        }
        catch { return false; } // UAC declined
    }

    /// <summary>Opens Chrome on its extensions page. False when Chrome isn't installed.</summary>
    public static bool OpenChromeExtensions()
    {
        string? chrome = null;
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var k = hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe");
            if (k?.GetValue("") is string path && File.Exists(path)) { chrome = path; break; }
        }
        if (chrome is null) return false;
        try { Process.Start(new ProcessStartInfo(chrome, "chrome://extensions") { UseShellExecute = false }); return true; }
        catch { return false; }
    }

    public static void Open(string uri)
    {
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch { }
    }
}
