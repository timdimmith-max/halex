using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Halex.Integrations;

public sealed record GameStats(long UniverseId, long RootPlaceId, string Name, long Playing);
public sealed record GameInfo(long UniverseId, string Name, string? Creator, string? IconUrl);

/// <summary>Public, unauthenticated Roblox endpoints only (SECURITY P-5). Cached in memory; at most one request per <c>gapSeconds</c>; failures return null.</summary>
public sealed class RobloxWebClient(HttpClient http, string apisBase = "https://apis.roblox.com", string gamesBase = "https://games.roblox.com", string thumbsBase = "https://thumbnails.roblox.com", double gapSeconds = 1)
{
    private readonly Dictionary<long, GameInfo?> _cache = [];
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTime _last = DateTime.MinValue;

    public async Task<GameInfo?> GetGameAsync(long placeId, CancellationToken ct)
    {
        if (_cache.TryGetValue(placeId, out var c)) return c;
        try
        {
            using var u = await GetJson($"{apisBase}/universes/v1/places/{placeId}/universe", ct);
            if (u.RootElement.TryGetProperty("universeId", out var uid) is false || uid.ValueKind != JsonValueKind.Number) return _cache[placeId] = null;
            var universe = uid.GetInt64();
            using var g = await GetJson($"{gamesBase}/v1/games?universeIds={universe}", ct);
            var d = g.RootElement.GetProperty("data")[0];
            var name = d.GetProperty("name").GetString() ?? "Unknown";
            var creator = d.TryGetProperty("creator", out var cr) && cr.TryGetProperty("name", out var cn) ? cn.GetString() : null;
            string? icon = null;
            try
            {
                using var t = await GetJson($"{thumbsBase}/v1/games/icons?universeIds={universe}&size=256x256&format=Png&isCircular=false", ct);
                icon = t.RootElement.GetProperty("data")[0].GetProperty("imageUrl").GetString();
                if (icon is not null && !(Uri.TryCreate(icon, UriKind.Absolute, out var iu) && iu.Scheme == "https")) icon = null;
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException) { }
            return _cache[placeId] = new GameInfo(universe, name, creator, icon);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException or TaskCanceledException)
        { return null; } // not cached: a transient failure shouldn't stick
    }

    private static bool Expected(Exception e) => e is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException or TaskCanceledException or FormatException;

    public async Task<long?> UniverseOfAsync(long placeId, CancellationToken ct)
    {
        try { using var u = await GetJson($"{apisBase}/universes/v1/places/{placeId}/universe", ct); return u.RootElement.GetProperty("universeId") is { ValueKind: JsonValueKind.Number } n ? n.GetInt64() : null; }
        catch (Exception e) when (Expected(e)) { return null; }
    }

    /// <summary>Name, start place and current players of up to 50 games in one request. Empty on failure.</summary>
    public async Task<IReadOnlyList<GameStats>> StatsAsync(IEnumerable<long> universes, CancellationToken ct)
    {
        try
        {
            using var g = await GetJson($"{gamesBase}/v1/games?universeIds={string.Join(',', universes.Take(50))}", ct);
            return [.. g.RootElement.GetProperty("data").EnumerateArray().Select(d => new GameStats(d.GetProperty("id").GetInt64(), d.GetProperty("rootPlaceId").GetInt64(), d.GetProperty("name").GetString() ?? "", d.GetProperty("playing").GetInt64()))];
        }
        catch (Exception e) when (Expected(e)) { return []; }
    }

    /// <summary>Icon images. Only Roblox's own image servers are asked, whatever the answer says.</summary>
    public async Task<IReadOnlyDictionary<long, byte[]>> IconsAsync(IEnumerable<long> universes, CancellationToken ct)
    {
        var res = new Dictionary<long, byte[]>();
        try
        {
            using var t = await GetJson($"{thumbsBase}/v1/games/icons?universeIds={string.Join(',', universes.Take(50))}&size=256x256&format=Png&isCircular=false", ct);
            foreach (var d in t.RootElement.GetProperty("data").EnumerateArray())
            {
                if (!d.TryGetProperty("imageUrl", out var i) || !Uri.TryCreate(i.GetString(), UriKind.Absolute, out var u) || !IsRobloxImage(u)) continue;
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(TimeSpan.FromSeconds(15));
                try
                {
                    using var r = await http.GetAsync(u, HttpCompletionOption.ResponseHeadersRead, cts.Token); r.EnsureSuccessStatusCode();
                    await r.Content.LoadIntoBufferAsync(2 << 20, cts.Token); res[d.GetProperty("targetId").GetInt64()] = await r.Content.ReadAsByteArrayAsync(cts.Token);
                }
                catch (Exception e) when (Expected(e)) { } // one missing icon shouldn't cost the others
            }
        }
        catch (Exception e) when (Expected(e)) { }
        return res;
    }

    public static bool IsRobloxImage(Uri u) => u.Scheme == "https" && u.Host.EndsWith(".rbxcdn.com", StringComparison.OrdinalIgnoreCase);

    private async Task<JsonDocument> GetJson(string url, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var wait = _last + TimeSpan.FromSeconds(gapSeconds) - DateTime.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
            _last = DateTime.UtcNow;
        }
        finally { _gate.Release(); }
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(TimeSpan.FromSeconds(10));
        using var res = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        res.EnsureSuccessStatusCode();
        if (res.Content.Headers.ContentLength > 1 << 20) throw new HttpRequestException("response too large");
        return await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(cts.Token), cancellationToken: cts.Token);
    }
}

/// <summary>Opt-in. Sends only the game SERVER's public IPv4 to the one allowlisted provider; never the user's IP or any id.</summary>
public sealed partial class RegionLookup(HttpClient http, string baseUrl = "https://ipinfo.io")
{
    private readonly Dictionary<string, string?> _cache = [];

    [GeneratedRegex(@"^\d{1,3}(\.\d{1,3}){3}$")] private static partial Regex Ipv4();

    public static bool IsPublic(string ip) =>
        IPAddress.TryParse(ip, out var a) && Ipv4().IsMatch(ip) && !IPAddress.IsLoopback(a) &&
        a.GetAddressBytes() is var b && !(b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254) || b[0] == 0);

    public async Task<string?> LookupAsync(string ip, CancellationToken ct)
    {
        if (!IsPublic(ip)) return null;
        if (_cache.TryGetValue(ip, out var c)) return c;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(TimeSpan.FromSeconds(8));
            using var doc = await JsonDocument.ParseAsync(await http.GetStreamAsync($"{baseUrl}/{ip}/json", cts.Token), cancellationToken: cts.Token);
            string? S(string k) => doc.RootElement.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var parts = new[] { S("city"), S("region"), S("country") }.Where(x => !string.IsNullOrWhiteSpace(x));
            return _cache[ip] = string.Join(", ", parts) is { Length: > 0 } r ? r : null;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException) { return null; }
    }
}
