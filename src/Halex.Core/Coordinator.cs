using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace Halex.Core;

public enum PipeCmd { Launch, ShowUi, RepairHandlers }
public sealed record PipeMessage(PipeCmd Cmd, string? Arg = null);

/// <summary>Single-instance leader election + closed-enum pipe protocol (ARCHITECTURE §10).</summary>
public sealed class Coordinator : IDisposable
{
    private readonly Mutex _mutex;
    private readonly string _pipe;
    public bool IsLeader { get; }

    private Coordinator(Mutex m, bool leader, string pipe) => (_mutex, IsLeader, _pipe) = (m, leader, pipe);

    private static string PipeName(string suffix) => $"Halex.Coordinator.{WindowsIdentity.GetCurrent().User!.Value}{suffix}";

    public static Coordinator Acquire(string suffix = "")
    {
        var m = new Mutex(false, @"Local\Halex.Coordinator" + suffix);
        bool got;
        try { got = m.WaitOne(0); }
        catch (AbandonedMutexException) { got = true; } // previous leader crashed; we own it now
        return new Coordinator(m, got, PipeName(suffix));
    }

    public async Task ServeAsync(Func<PipeMessage, Task> handler, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var server = new NamedPipeServerStream(_pipe, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try { await server.WaitForConnectionAsync(ct); }
            catch (OperationCanceledException) { server.Dispose(); return; }
            catch (IOException) { server.Dispose(); continue; } // client vanished while connecting: keep serving
            _ = Task.Run(async () =>
            {
                using (server)
                {
                    var reply = "rejected";
                    try
                    {
                        var msg = await ReadAsync(server, ct);
                        if (msg is not null && Enum.IsDefined(msg.Cmd) && (msg.Cmd != PipeCmd.Launch || Validate(msg.Arg)))
                        {
                            _ = handler(msg); reply = "ok";
                        }
                    }
                    catch (Exception e) when (e is IOException or JsonException or OperationCanceledException) { }
                    await server.WriteAsync(Encoding.UTF8.GetBytes(reply), ct);
                }
            }, ct);
        }
    }

    /// <summary>The pipe is a trust boundary: re-validate the URI in the leader.</summary>
    private static bool Validate(string? arg)
    {
        try { LaunchRequest.Parse(arg ?? ""); return true; } catch (UriException) { return false; }
    }

    private static async Task<PipeMessage?> ReadAsync(Stream s, CancellationToken ct)
    {
        var buf = new byte[64 * 1024]; var n = 0;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(2000);
        while (n < buf.Length)
        {
            var r = await s.ReadAsync(buf.AsMemory(n), cts.Token);
            if (r == 0) break;
            n += r;
            if (Array.IndexOf(buf, (byte)'\n', 0, n) >= 0) break;
        }
        return JsonSerializer.Deserialize<PipeMessage>(Encoding.UTF8.GetString(buf, 0, n).Trim());
    }

    /// <returns>true if the leader accepted the message.</returns>
    public static async Task<bool> SendAsync(PipeMessage m, string suffix = "", int timeoutMs = 5000)
    {
        try
        {
            using var c = new NamedPipeClientStream(".", PipeName(suffix), PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await c.ConnectAsync(timeoutMs);
            await c.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(m) + "\n"));
            var buf = new byte[16];
            var n = await c.ReadAsync(buf);
            return Encoding.UTF8.GetString(buf, 0, n) == "ok";
        }
        catch (Exception e) when (e is TimeoutException or IOException) { return false; }
    }

    public void Dispose() { if (IsLeader) try { _mutex.ReleaseMutex(); } catch (ApplicationException) { } _mutex.Dispose(); }
}
