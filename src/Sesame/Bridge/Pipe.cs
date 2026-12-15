using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json.Nodes;
using Sesame.Core.Bridge;
using Microsoft.Win32;

namespace Sesame.Bridge;

/// <summary>Names and registration shared by the app and its native-messaging host.</summary>
internal static class Pipe
{
    public const string HostName = "dev.malthen.sesame";
    public const string ExtensionId = "hgjfjkahfgapfjjaeljdcjmbkmkoohkb";
    public const string ExtensionOrigin = "chrome-extension://" + ExtensionId + "/";

    /// <summary>One pipe per Windows user; CurrentUserOnly also makes Windows refuse other users.</summary>
    public static string Name => "sesame-" + WindowsIdentity.GetCurrent().User!.Value;

    /// <summary>Registers this exe as the native-messaging host for Chrome and Edge (per user, no admin).</summary>
    public static void Register(string dir)
    {
        string exe = Environment.ProcessPath!;
        string manifest = Path.Combine(dir, "native-host.json");
        var json = new JsonObject
        {
            ["name"] = HostName,
            ["description"] = "Sesame password vault",
            ["path"] = exe,
            ["type"] = "stdio",
            ["allowed_origins"] = new JsonArray(ExtensionOrigin),
        };
        Directory.CreateDirectory(dir);
        File.WriteAllText(manifest, json.ToJsonString(new() { WriteIndented = true }));
        foreach (var browser in new[] { @"Software\Google\Chrome\NativeMessagingHosts\", @"Software\Microsoft\Edge\NativeMessagingHosts\" })
            using (var k = Registry.CurrentUser.CreateSubKey(browser + HostName)) k.SetValue("", manifest);
    }

    public static void Unregister()
    {
        foreach (var browser in new[] { @"Software\Google\Chrome\NativeMessagingHosts\", @"Software\Microsoft\Edge\NativeMessagingHosts\" })
            Registry.CurrentUser.DeleteSubKeyTree(browser + HostName, throwOnMissingSubKey: false);
    }

    /// <summary>Sends one request to the running app. Null when it isn't running.</summary>
    public static byte[]? Ask(byte[] request, int timeoutMs = 1500)
    {
        try
        {
            using var c = new NamedPipeClientStream(".", Name, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            c.Connect(timeoutMs);
            NativeMessaging.Write(c, request);
            return NativeMessaging.Read(c);
        }
        catch (Exception e) when (e is TimeoutException or IOException) { return null; }
    }

    /// <summary>True only when the process on the other end is this same Sesame.exe.</summary>
    public static bool ClientIsUs(NamedPipeServerStream s)
    {
        if (!GetNamedPipeClientProcessId(s.SafePipeHandle.DangerousGetHandle(), out uint pid)) return false;
        try
        {
            using var p = Process.GetProcessById((int)pid);
            return string.Equals(p.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(IntPtr pipe, out uint clientProcessId);
}
