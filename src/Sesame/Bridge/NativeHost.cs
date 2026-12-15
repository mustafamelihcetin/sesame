using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Sesame.Core.Bridge;

namespace Sesame.Bridge;

/// <summary>
/// Runs when Chrome starts Sesame.exe for the extension: relays each message to the running app.
/// Holds no secrets and opens no network connection; it only knows the pipe.
/// </summary>
internal static class NativeHost
{
    public static void Run(string origin)
    {
        using var stdin = Console.OpenStandardInput();
        using var stdout = Console.OpenStandardOutput();
        while (true)
        {
            byte[]? msg;
            try { msg = NativeMessaging.Read(stdin); } catch { return; }
            if (msg is null) return;

            JsonObject req;
            try { req = JsonNode.Parse(msg) as JsonObject ?? []; } catch { req = []; }
            req["origin"] = origin; // set by Chrome on our command line, never taken from the message
            byte[] reply = Pipe.Ask(JsonSerializer.SerializeToUtf8Bytes(req)) ?? NotRunning(req);
            NativeMessaging.Write(stdout, reply);
        }
    }

    private static byte[] NotRunning(JsonObject req)
    {
        if ((string?)req["type"] is "query" or "show")
            try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false }); } catch { }
        return JsonSerializer.SerializeToUtf8Bytes(new JsonObject { ["ok"] = false, ["locked"] = true, ["notRunning"] = true });
    }
}
