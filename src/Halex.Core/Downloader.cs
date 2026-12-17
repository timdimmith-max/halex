using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace Halex.Core;

public sealed record RetryPolicy(int AttemptsPerHost = 3, int Rotations = 2, TimeSpan? BaseDelay = null, TimeSpan? Stall = null)
{
    public TimeSpan Delay(int attempt)
    {
        var d = (BaseDelay ?? TimeSpan.FromMilliseconds(400)) * Math.Pow(3, attempt);
        return d * (0.75 + Random.Shared.NextDouble() * 0.5); // ±25% jitter
    }
    public TimeSpan StallTimeout => Stall ?? TimeSpan.FromSeconds(15);
}

/// <summary>
/// Resumable, mirror-failover package download with MD5 verification (ARCHITECTURE §7).
/// Resume uses the manifest MD5 as If-Range validator: verified live that the CDN ETag equals the package MD5.
/// </summary>
/// <summary>Shared token bucket: caps total download bandwidth across parallel transfers.</summary>
public sealed class RateLimiter(long bytesPerSecond)
{
    private readonly object _l = new();
    private long _nextTicks; // Stopwatch ticks when the bucket allows the next byte

    public async ValueTask WaitAsync(int bytes, CancellationToken ct)
    {
        if (bytesPerSecond <= 0) return;
        long delayTicks;
        lock (_l)
        {
            var now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (_nextTicks < now - System.Diagnostics.Stopwatch.Frequency / 4) _nextTicks = now - System.Diagnostics.Stopwatch.Frequency / 4; // ≤ 250 ms burst
            _nextTicks += bytes * System.Diagnostics.Stopwatch.Frequency / bytesPerSecond;
            delayTicks = _nextTicks - now;
        }
        if (delayTicks > System.Diagnostics.Stopwatch.Frequency / 100) await Task.Delay(TimeSpan.FromSeconds((double)delayTicks / System.Diagnostics.Stopwatch.Frequency), ct);
    }
}

public sealed class Downloader(HttpClient http, MirrorSelector mirrors, RetryPolicy? policy = null, bool requireHttps = true, RateLimiter? limiter = null)
{
    private readonly RetryPolicy _p = policy ?? new();
    /// <summary>Raised when a mirror answers 429/503/403 so the installer can lower parallelism.</summary>
    public event Action? RateLimited;

    /// <summary>Returns path of a fully verified file in <paramref name="tempDir"/> (named by md5).</summary>
    public async Task<string> DownloadAsync(string relPath, PackageRecord rec, string tempDir, IProgress<long>? bytes, CancellationToken ct)
    {
        Directory.CreateDirectory(tempDir);
        var part = Path.Combine(tempDir, rec.Md5 + ".part");
        var done = Path.Combine(tempDir, rec.Md5 + ".zip");
        if (File.Exists(done)) { bytes?.Report(rec.PackedSize); return done; }

        Exception? last = null;
        var hashFailures = 0;
        var reported = new System.Runtime.CompilerServices.StrongBox<long>(0); // bytes already counted, so retries/resumes don't double-count
        for (var round = 0; round < _p.Rotations; round++)
            foreach (var host in mirrors.Ordered())
            {
                if (requireHttps && host.Scheme != Uri.UriSchemeHttps) throw new DownloadException("HLX-DL-010", "mirror must be https");
                for (var attempt = 0; attempt < _p.AttemptsPerHost; attempt++)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var sw = System.Diagnostics.Stopwatch.StartNew();
                        var got = await FetchAsync(new Uri(host, relPath), rec, part, bytes, reported, ct);
                        if (got > 256 * 1024) mirrors.Throughput(host, got, sw.Elapsed);
                        if (!await Md5Matches(part, rec.Md5, ct))
                        {
                            File.Delete(part);
                            mirrors.Failure(host);
                            if (++hashFailures >= 2) throw new DownloadException("HLX-DL-003", $"{rec.Name}: MD5 mismatch from two sources");
                            last = new DownloadException("HLX-DL-003", "md5 mismatch");
                            break; // try the next mirror
                        }
                        File.Move(part, done, true);
                        mirrors.Success(host);
                        return done;
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                    catch (DownloadException e) when (e.Code == "HLX-DL-003") { throw; }
                    catch (RetryAfterException e)
                    {
                        mirrors.Failure(host, e.Wait); last = e; break; // blocked/rate-limited: leave this host
                    }
                    catch (Exception e) when (e is HttpRequestException or IOException or TaskCanceledException or DownloadException)
                    {
                        last = e;
                        if (e is IOException io && (io.HResult & 0xFFFF) == 112) throw new DownloadException("HLX-DL-020", "disk full", e);
                        if (attempt + 1 < _p.AttemptsPerHost) await Task.Delay(_p.Delay(attempt), ct);
                        else mirrors.Failure(host);
                    }
                }
            }
        throw new DownloadException("HLX-DL-001", $"{rec.Name}: all mirrors failed", last);
    }

    private async Task<long> FetchAsync(Uri url, PackageRecord rec, string part, IProgress<long>? bytes, System.Runtime.CompilerServices.StrongBox<long> reported, CancellationToken ct)
    {
        long have = File.Exists(part) ? new FileInfo(part).Length : 0;
        if (have > rec.PackedSize) { File.Delete(part); have = 0; }
        if (have == rec.PackedSize) { Sync(bytes, reported, have); return 0; } // complete; caller verifies

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (have > 0)
        {
            req.Headers.Range = new RangeHeaderValue(have, null);
            req.Headers.IfRange = new RangeConditionHeaderValue(new EntityTagHeaderValue($"\"{rec.Md5}\""));
        }
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stall.CancelAfter(TimeSpan.FromSeconds(10)); // time to first byte of headers
        using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, stall.Token);

        if (res.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
        { RateLimited?.Invoke(); throw new RetryAfterException(Math.Min(30, (int)(res.Headers.RetryAfter?.Delta?.TotalSeconds ?? 5))); }
        if (res.StatusCode == HttpStatusCode.Forbidden) { RateLimited?.Invoke(); throw new RetryAfterException(300); }
        if (res.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable) { File.Delete(part); throw new DownloadException("HLX-DL-416", "range not satisfiable"); }
        res.EnsureSuccessStatusCode();

        var append = res.StatusCode == HttpStatusCode.PartialContent && have > 0;
        if (!append) have = 0; // server ignored Range: restart this package
        Sync(bytes, reported, have);

        await using var src = await res.Content.ReadAsStreamAsync(stall.Token);
        await using var dst = new FileStream(part, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None);
        var buf = new byte[81920]; int n; long total = 0;
        while (true)
        {
            stall.CancelAfter(_p.StallTimeout); // no bytes for StallTimeout => abort attempt
            n = await src.ReadAsync(buf, stall.Token);
            if (n == 0) break;
            await dst.WriteAsync(buf.AsMemory(0, n), ct);
            bytes?.Report(n); reported.Value += n; total += n;
            if (limiter is not null) await limiter.WaitAsync(n, ct);
        }
        return total;
    }

    /// <summary>Small text resource (manifest) with mirror failover; capped at 256 KB.</summary>
    public async Task<string> FetchTextAsync(string relPath, CancellationToken ct)
    {
        Exception? last = null;
        for (var round = 0; round < _p.Rotations; round++)
            foreach (var host in mirrors.Ordered())
            {
                if (requireHttps && host.Scheme != Uri.UriSchemeHttps) throw new DownloadException("HLX-DL-010", "mirror must be https");
                for (var attempt = 0; attempt < _p.AttemptsPerHost; attempt++)
                {
                    try
                    {
                        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        cts.CancelAfter(TimeSpan.FromSeconds(20));
                        using var res = await http.GetAsync(new Uri(host, relPath), HttpCompletionOption.ResponseHeadersRead, cts.Token);
                        if (res.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests or HttpStatusCode.NotFound) { mirrors.Failure(host, TimeSpan.FromMinutes(1)); break; }
                        res.EnsureSuccessStatusCode();
                        if (res.Content.Headers.ContentLength > 256 * 1024) throw new DownloadException("HLX-DL-011", "manifest too large");
                        var t = await res.Content.ReadAsStringAsync(cts.Token);
                        mirrors.Success(host);
                        return t;
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                    catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
                    {
                        last = e;
                        if (attempt + 1 < _p.AttemptsPerHost) await Task.Delay(_p.Delay(attempt), ct); else mirrors.Failure(host);
                    }
                }
            }
        throw new DownloadException("HLX-DL-002", $"{relPath}: all mirrors failed", last);
    }

    private static void Sync(IProgress<long>? p, System.Runtime.CompilerServices.StrongBox<long> reported, long actual)
    {
        if (actual != reported.Value) p?.Report(actual - reported.Value);
        reported.Value = actual;
    }

    private static async Task<bool> Md5Matches(string file, string md5, CancellationToken ct)
    {
        await using var s = File.OpenRead(file);
        return Convert.ToHexStringLower(await MD5.HashDataAsync(s, ct)) == md5;
    }

    private sealed class RetryAfterException(int seconds) : Exception("rate limited") { public TimeSpan Wait { get; } = TimeSpan.FromSeconds(seconds); }
}
