using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Nodes;
using Sesame.Core.Bridge;

namespace Sesame.Bridge;

/// <summary>Serves the native-messaging host (and a second Sesame launch) while the app runs.</summary>
/// <remarks><paramref name="handle"/> runs each request on the UI thread, so a lock can never land halfway through one.</remarks>
internal sealed class PipeServer(Func<JsonObject, Task<JsonObject>> handle, Func<string, Task<bool>> trustOrigin) : IDisposable
{
    private readonly CancellationTokenSource _stop = new();

    public void Start() => _ = Task.Run(LoopAsync);

    private async Task LoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            NamedPipeServerStream s;
            try
            {
                s = new NamedPipeServerStream(Pipe.Name, PipeDirection.InOut, 4, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await s.WaitForConnectionAsync(_stop.Token);
            }
            catch (OperationCanceledException) { return; }
            catch { await Task.Delay(500); continue; }
            _ = Task.Run(() => ServeAsync(s));
        }
    }

    private async Task ServeAsync(NamedPipeServerStream s)
    {
        await using (s)
        {
            try
            {
                if (!Pipe.ClientIsUs(s)) return;
                byte[]? msg = NativeMessaging.Read(s);
                if (msg is null || JsonNode.Parse(msg) is not JsonObject req) return;
                string origin = (string?)req["origin"] ?? "";
                JsonObject resp;
                if (origin == "local") resp = await handle(new JsonObject { ["type"] = "show" });
                else if (origin != Pipe.ExtensionOrigin) resp = new() { ["ok"] = false, ["error"] = "unknownExtension" };
                else if (!await trustOrigin(origin)) resp = new() { ["ok"] = false, ["error"] = "notPaired" };
                else resp = await handle(req);
                NativeMessaging.Write(s, JsonSerializer.SerializeToUtf8Bytes(resp));
            }
            catch { /* a broken client never takes the app down */ }
        }
    }

    public void Dispose() => _stop.Cancel();
}
