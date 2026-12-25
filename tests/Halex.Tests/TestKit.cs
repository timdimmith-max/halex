using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace Halex.Tests;

public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "halex-test-" + Guid.NewGuid().ToString("N")[..8]);
    public TempDir() => Directory.CreateDirectory(Path);
    public string Combine(params string[] p) => System.IO.Path.Combine([Path, .. p]);
    public void Dispose() { try { Directory.Delete(Path, true); } catch { } }
}

public static class Zips
{
    public static byte[] Make(params (string Name, byte[] Data)[] entries)
    {
        using var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
            foreach (var (n, d) in entries) { var e = z.CreateEntry(n); using var s = e.Open(); s.Write(d); }
        return ms.ToArray();
    }
    public static byte[] Make(params (string, string)[] e) => Make(e.Select(x => (x.Item1, Encoding.UTF8.GetBytes(x.Item2))).ToArray());
    public static string Md5(byte[] d) => Convert.ToHexStringLower(MD5.HashData(d));
    public static string Write(string dir, string name, byte[] data) { var p = System.IO.Path.Combine(dir, name); File.WriteAllBytes(p, data); return p; }
}

/// <summary>Tiny in-process HTTP server (loopback) with Range support and scripted failures.</summary>
public sealed class TestServer : IDisposable
{
    private readonly HttpListener _l;
    public Dictionary<string, byte[]> Files { get; } = [];
    public Func<HttpListenerRequest, int?>? Fault { get; set; } // return status code to force a failure
    public Func<HttpListenerRequest, string?>? Redirect { get; set; } // return a URL to answer 302
    public Func<string, byte[], byte[]>? Corrupt { get; set; }
    public int Requests;
    public TimeSpan Delay { get; set; }
    private int _inflight;
    public List<(DateTime Start, int Inflight, string Path)> Log { get; } = [];
    public List<string> RangeHeaders { get; } = [];
    public Uri Base { get; }

    public TestServer()
    {
        for (var port = 20000 + Random.Shared.Next(20000); ; port++)
        {
            var l = new HttpListener(); // a listener whose Start fails (port taken) is disposed: use a fresh one per try
            try { l.Prefixes.Add($"http://127.0.0.1:{port}/"); l.Start(); _l = l; Base = new($"http://127.0.0.1:{port}/"); break; }
            catch (HttpListenerException) { }
        }
        _ = Task.Run(Loop);
    }

    private async Task Loop()
    {
        try
        {
            while (_l.IsListening)
            {
                HttpListenerContext c;
                try { c = await _l.GetContextAsync(); } catch { return; }
                _ = Task.Run(() => Handle(c));
            }
        }
        catch (ObjectDisposedException) { } // server disposed while the loop was checking: normal at test end
    }

    private void Handle(HttpListenerContext c)
    {
        Interlocked.Increment(ref Requests);
        var inflight = Interlocked.Increment(ref _inflight);
        lock (Log) Log.Add((DateTime.UtcNow, inflight, c.Request.Url!.AbsolutePath));
        try
        {
            if (Delay > TimeSpan.Zero) Thread.Sleep(Delay);
            if (Fault?.Invoke(c.Request) is { } code) { c.Response.StatusCode = code; c.Response.Close(); return; }
            if (Redirect?.Invoke(c.Request) is { } to) { c.Response.Redirect(to); c.Response.Close(); return; }
            var path = c.Request.Url!.AbsolutePath.TrimStart('/');
            if (!Files.TryGetValue(path, out var data)) { c.Response.StatusCode = 404; c.Response.Close(); return; }
            if (Corrupt is not null) data = Corrupt(path, data);
            var range = c.Request.Headers["Range"];
            if (range is not null) lock (RangeHeaders) RangeHeaders.Add(range);
            if (range is not null && range.StartsWith("bytes=") && long.TryParse(range[6..].TrimEnd('-'), out var from))
            {
                c.Response.StatusCode = 206;
                c.Response.ContentLength64 = data.Length - from;
                c.Response.OutputStream.Write(data, (int)from, data.Length - (int)from);
            }
            else { c.Response.ContentLength64 = data.Length; c.Response.OutputStream.Write(data); }
            c.Response.Close();
        }
        catch { try { c.Response.Abort(); } catch { } }
        finally { Interlocked.Decrement(ref _inflight); }
    }

    public void Dispose() { try { _l.Stop(); _l.Close(); } catch { } }
}
