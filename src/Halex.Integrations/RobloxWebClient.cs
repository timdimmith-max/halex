using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Halex.Integrations;

public sealed record GameInfo(long UniverseId, string Name, string? Creator, string? IconUrl);

/// <summary>Public, unauthenticated Roblox endpoints only (SECURITY P-5). Cached in memory; 1 request/second global cap; failures return null.</summary>
public sealed class RobloxWebClient(HttpClient http, string apisBase = "https://apis.roblox.com", string gamesBase = "https://games.roblox.com", string thumbsBase = "https://thumbnails.roblox.com")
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

    private async Task<JsonDocument> GetJson(string url, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var wait = _last + TimeSpan.FromSeconds(1) - DateTime.UtcNow;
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
