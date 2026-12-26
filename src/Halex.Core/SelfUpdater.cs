using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace Halex.Core;

/// <summary>Release coordinates. Both blank until the maintainer sets them: updates then stay disabled (fail closed).</summary>
public static class Release
{
    public const string Repo = "timdimmith-max/halex"; // owner/name of the GitHub repository
    public const string PublicKeyB64 = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEZn+FsU8Z2ib5URhAu5aVtCbCV2P0woHSaF71QtnCeFSJ0i7gK5+MkwXmwNoId5s+3zHeK18lpEvap8VH8MPvog==;MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEkUiOhdVVwdaSMY7/frwESPlqLeX4SbzMCwP5wAhUz0BBVe8IsA/IgzqZFZsWISXJg4PTw4bNLmGr1UVRL4ngBQ=="; // main;backup: base64 SPKI of the ECDSA P-256 release-signing key; the private half lives only with the maintainer (HALEX_SIGNING_KEY)
    public static bool Configured => Repo.Length > 0 && PublicKeyB64.Length > 0;
}

public sealed record CompatInfo(int SchemaVersion, string[]? Disable, string? Message, Dictionary<string, string>? Packages = null);
public sealed record ReleaseInfo(Version Version, string Tag, Uri ExeUrl, Uri SumsUrl, Uri SigUrl);

/// <summary>
/// GitHub Releases self-update (FEATURES F-07). Trust chain: ECDSA signature over SHA256SUMS (embedded key) → SHA-256 of the exe.
/// A hash fetched from the same page proves integrity only; the signature provides authenticity.
/// </summary>
public sealed class SelfUpdater(HttpClient http, string repo, string publicKeyB64,
    IReadOnlyList<string>? allowedHosts = null, string apiBase = "https://api.github.com", bool requireHttps = true)
{
    private readonly IReadOnlyList<string> _hosts = allowedHosts ?? ["api.github.com", "github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com"];

    /// <summary>GET that follows redirects itself so every hop is checked (the HttpClient must have automatic redirects off).</summary>
    private async Task<HttpResponseMessage> SendAsync(Uri url, string? accept, CancellationToken ct)
    {
        for (var hop = 0; hop < 5; hop++)
        {
            if (!AllowedUrl(url)) throw new HalexException("HLX-UPD-004", $"host not allowed: {url.Host}");
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.UserAgent.ParseAdd("Halex"); // generic: no version, machine or user data
            if (accept is not null) req.Headers.Accept.ParseAdd(accept);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if ((int)res.StatusCode is < 300 or >= 400 || res.Headers.Location is not { } loc) return res;
            res.Dispose(); url = loc.IsAbsoluteUri ? loc : new Uri(url, loc);
        }
        throw new HalexException("HLX-UPD-006", "too many redirects");
    }

    private const string GitHubJson = "application/vnd.github+json";

    public static string ExeAssetName(Version v) => $"Halex-win-x64-{v}.exe";

    public async Task<ReleaseInfo?> CheckAsync(Version current, bool includePrerelease, CancellationToken ct)
    {
        using var res = await SendAsync(new($"{apiBase}/repos/{repo}/releases" + (includePrerelease ? "" : "/latest")), GitHubJson, ct);
        if (res.StatusCode == HttpStatusCode.NotFound) return null; // no release yet
        // not the same as "up to date"
        if (res.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests) throw new HalexException("HLX-UPD-007", "GitHub is limiting requests from this network right now");
        res.EnsureSuccessStatusCode();
        if (res.Content.Headers.ContentLength > 4 << 20) return null;
        using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var items = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToList() : [doc.RootElement];
        foreach (var r in items)
        {
            if (r.TryGetProperty("draft", out var d) && d.GetBoolean()) continue;
            if (!includePrerelease && r.TryGetProperty("prerelease", out var pr) && pr.GetBoolean()) continue;
            var tag = r.GetProperty("tag_name").GetString() ?? "";
            if (!Version.TryParse(tag.TrimStart('v'), out var v) || v <= current) continue; // strictly newer only (anti-downgrade)
            Uri? Find(string name) => r.GetProperty("assets").EnumerateArray()
                .Where(a => a.GetProperty("name").GetString() == name).Select(a => Uri.TryCreate(a.GetProperty("browser_download_url").GetString(), UriKind.Absolute, out var u) ? u : null).FirstOrDefault();
            var exe = Find(ExeAssetName(v)); var sums = Find("SHA256SUMS"); var sig = Find("SHA256SUMS.sig");
            if (exe is null || sums is null || sig is null || !new[] { exe, sums, sig }.All(AllowedUrl)) continue;
            return new(v, tag, exe, sums, sig);
        }
        return null;
    }

    /// <summary>
    /// Kill switch: the latest release may carry a signed compat.json (features to disable if Roblox changes policy).
    /// Returns null when absent or when the signature doesn't verify; it can only ever turn features OFF.
    /// </summary>
    public async Task<CompatInfo?> FetchCompatAsync(CancellationToken ct)
    {
        using var res = await SendAsync(new($"{apiBase}/repos/{repo}/releases/latest"), GitHubJson, ct);
        if (res.StatusCode == HttpStatusCode.NotFound) return null;
        res.EnsureSuccessStatusCode();
        if (res.Content.Headers.ContentLength > 4 << 20) return null;
        using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        Uri? Find(string name) => doc.RootElement.GetProperty("assets").EnumerateArray().Where(a => a.GetProperty("name").GetString() == name)
            .Select(a => Uri.TryCreate(a.GetProperty("browser_download_url").GetString(), UriKind.Absolute, out var u) ? u : null).FirstOrDefault();
        var body = Find("compat.json"); var sig = Find("compat.json.sig");
        if (body is null || sig is null || !AllowedUrl(body) || !AllowedUrl(sig)) return null;
        var data = await GetBytesAsync(body, 64 * 1024, ct); var s = await GetBytesAsync(sig, 4096, ct);
        if (!VerifySignature(data, s, publicKeyB64)) return null;
        try { return JsonSerializer.Deserialize<CompatInfo>(data, new JsonSerializerOptions(JsonSerializerDefaults.Web)); } catch (JsonException) { return null; }
    }

    /// <summary>Restore the previous build after a bad update: current → .bad, .old → current.</summary>
    public static bool Rollback(string currentExe)
    {
        var old = currentExe + ".old";
        if (!File.Exists(old)) return false;
        File.Move(currentExe, currentExe + ".bad", true);
        File.Move(old, currentExe);
        return true;
    }

    private bool AllowedUrl(Uri u) => (!requireHttps || u.Scheme == Uri.UriSchemeHttps) && _hosts.Contains(u.Host, StringComparer.OrdinalIgnoreCase);

    /// <summary>Downloads and verifies; returns the path of a verified exe. Throws HalexException(HLX-UPD-*) on any mismatch.</summary>
    public async Task<string> DownloadVerifiedAsync(ReleaseInfo rel, string dir, CancellationToken ct, IProgress<double>? progress = null, RateLimiter? limiter = null)
    {
        Directory.CreateDirectory(dir);
        var sums = await GetBytesAsync(rel.SumsUrl, 1 << 20, ct);
        var sig = await GetBytesAsync(rel.SigUrl, 4096, ct);
        if (!VerifySignature(sums, sig, publicKeyB64)) throw new HalexException("HLX-UPD-001", "signature on SHA256SUMS is invalid");
        var want = ParseSums(System.Text.Encoding.UTF8.GetString(sums)).GetValueOrDefault(ExeAssetName(rel.Version))
            ?? throw new HalexException("HLX-UPD-002", "exe not listed in SHA256SUMS");
        var path = Path.Combine(dir, ExeAssetName(rel.Version));
        if (File.Exists(path) && FileMatches(path, want)) return path; // finished earlier but Halex closed before installing it
        foreach (var f in Directory.EnumerateFiles(dir, "Halex-win-x64-*")) try { File.Delete(f); } catch (IOException) { } // other versions, broken downloads

        var part = path + ".part";
        await StreamToFileAsync(rel.ExeUrl, part, 300 << 20, progress, limiter, ct);
        if (!FileMatches(part, want)) { File.Delete(part); throw new HalexException("HLX-UPD-003", "SHA-256 mismatch"); }
        File.Move(part, path, true);
        return path;
    }

    private static bool FileMatches(string path, string sha)
    {
        using var s = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(s)).Equals(sha, StringComparison.OrdinalIgnoreCase);
    }

    private async Task StreamToFileAsync(Uri url, string path, long max, IProgress<double>? progress, RateLimiter? limiter, CancellationToken ct)
    {
        using var res = await SendAsync(url, null, ct);
        res.EnsureSuccessStatusCode();
        var total = res.Content.Headers.ContentLength ?? 0;
        if (total > max) throw new HalexException("HLX-UPD-005", "asset too large");
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        await using var s = await res.Content.ReadAsStreamAsync(ct);
        await using var f = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        var buf = new byte[81920]; int n; long done = 0; var shown = -1;
        while (true)
        {
            stall.CancelAfter(TimeSpan.FromSeconds(30)); // a dead connection must not leave "Downloading…" up forever
            if ((n = await s.ReadAsync(buf, stall.Token)) == 0) break;
            if ((done += n) > max) throw new HalexException("HLX-UPD-005", "asset too large");
            await f.WriteAsync(buf.AsMemory(0, n), ct);
            if (total > 0 && (int)(done * 100 / total) is var pct && pct != shown) { shown = pct; progress?.Report((double)done / total); }
            if (limiter is not null) await limiter.WaitAsync(n, ct);
        }
    }

    private async Task<byte[]> GetBytesAsync(Uri url, int max, CancellationToken ct)
    {
        using var res = await SendAsync(url, null, ct);
        res.EnsureSuccessStatusCode();
        if (res.Content.Headers.ContentLength > max) throw new HalexException("HLX-UPD-005", "asset too large");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var ms = new MemoryStream();
        await using var s = await res.Content.ReadAsStreamAsync(timeout.Token);
        var buf = new byte[81920]; int n;
        while ((n = await s.ReadAsync(buf, timeout.Token)) > 0) { ms.Write(buf, 0, n); if (ms.Length > max) throw new HalexException("HLX-UPD-005", "asset too large"); }
        return ms.ToArray();
    }

    /// <param name="pubB64">one key, or several separated by ';' (any may sign: a backup key can take over if the main one is lost)</param>
    public static bool VerifySignature(byte[] data, byte[] sig, string pubB64) => pubB64.Split(';').Any(k => VerifyOne(data, sig, k));

    private static bool VerifyOne(byte[] data, byte[] sig, string pubB64)
    {
        if (pubB64.Length == 0) return false;
        try { using var k = ECDsa.Create(); k.ImportSubjectPublicKeyInfo(Convert.FromBase64String(pubB64), out _); return k.VerifyData(data, sig, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation); }
        catch (Exception e) when (e is CryptographicException or FormatException) { return false; }
    }

    public static (string Pub, string Priv) GenerateKeys()
    {
        using var k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (Convert.ToBase64String(k.ExportSubjectPublicKeyInfo()), Convert.ToBase64String(k.ExportPkcs8PrivateKey()));
    }

    public static byte[] Sign(byte[] data, string privB64)
    {
        using var k = ECDsa.Create(); k.ImportPkcs8PrivateKey(Convert.FromBase64String(privB64), out _);
        return k.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }

    /// <summary>"sha256  filename" lines (sha256sum format).</summary>
    public static Dictionary<string, string> ParseSums(string text)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var l in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = l.Trim().Split([' ', '*'], 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (p.Length == 2 && p[0].Length == 64 && p[0].All(Uri.IsHexDigit)) d[p[1]] = p[0];
        }
        return d;
    }

    /// <summary>Windows allows renaming a running exe: move it aside and drop the new one in place. Rolls back if the copy fails.</summary>
    public static void Swap(string verifiedExe, string currentExe)
    {
        var old = currentExe + ".old";
        if (File.Exists(old)) File.Delete(old);
        File.Move(currentExe, old);
        try { File.Copy(verifiedExe, currentExe); }
        catch { File.Move(old, currentExe, true); throw; } // roll back so the next start still works
    }

    /// <summary>Swap, then start the new exe so the old process can exit (user-initiated "Update now").</summary>
    public static void SwapAndRestart(string verifiedExe, string currentExe)
    {
        Swap(verifiedExe, currentExe);
        var psi = new ProcessStartInfo(currentExe) { UseShellExecute = false };
        psi.ArgumentList.Add("--self-update-finish"); psi.ArgumentList.Add(Environment.ProcessId.ToString());
        Process.Start(psi)?.Dispose();
    }

    /// <summary>Called by the new instance: wait for the old process to let go. The .old file stays until this build is proven (rollback needs it).</summary>
    public static void WaitForOld(int oldPid)
    {
        try { using var p = Process.GetProcessById(oldPid); p.WaitForExit(10_000); } catch (ArgumentException) { }
    }
}
