using System.Text.RegularExpressions;

namespace Halex.Core;

/// <summary>
/// A validated launch URI. Holds the ticket (a bearer credential): ToString() never shows it (SECURITY P-6).
/// The argument handed to the Player is rebuilt from validated tokens only, never the raw input.
/// </summary>
public sealed partial class LaunchRequest
{
    private readonly List<(string Key, string Raw)> _fields;
    private readonly string? _deepLink;

    public string Scheme { get; }
    public long? PlaceId { get; }
    /// <summary>Private-server joins carry an access/link code; used to keep them out of Discord presence by default.</summary>
    public bool IsPrivate { get; }
    /// <summary>Field names left out of the rebuilt link because Halex doesn't know them or their value looked wrong.</summary>
    public IReadOnlyList<string> Dropped { get; private init; } = [];
    public string? Channel => Get("channel") is { Length: > 0 } c ? c : null;

    private LaunchRequest(string scheme, List<(string, string)> fields, string? deepLink, long? placeId, bool isPrivate = false)
        => (Scheme, _fields, _deepLink, PlaceId, IsPrivate) = (scheme, fields, deepLink, placeId, isPrivate);

    private string? Get(string k) => _fields.FirstOrDefault(f => f.Key == k).Raw;

    public override string ToString() => $"LaunchRequest({Scheme}, place={PlaceId?.ToString() ?? "?"})";

    /// <summary>The single argv element for RobloxPlayerBeta.exe. launchtime is refreshed so a slow install doesn't hand the client a stale value.</summary>
    public string ToArgument(long launchTimeMs)
    {
        if (_deepLink is not null) return _deepLink;
        var parts = new List<string> { "1" };
        foreach (var (k, v) in _fields)
            parts.Add(k == "launchtime" ? $"launchtime:{launchTimeMs}" : $"{k}:{v}");
        return "roblox-player:" + string.Join('+', parts);
    }

    // ---- parser ----
    private static readonly Dictionary<string, Regex> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        ["launchmode"] = Rx("^(play|app)$"),
        ["gameinfo"] = Rx(@"^[A-Za-z0-9._~%/=-]{1,4096}$"),
        ["launchtime"] = Rx(@"^\d{10,16}$"),
        ["placelauncherurl"] = Rx(@"^[A-Za-z0-9._~%-]{1,4096}$"),
        ["browsertrackerid"] = Rx(@"^\d{1,20}$"),
        ["robloxlocale"] = Rx(@"^[A-Za-z]{2,3}([_-][A-Za-z0-9]{2,8}){0,2}$"), // en_us, fil_ph, ar_001, zh_hans
        ["gamelocale"] = Rx(@"^[A-Za-z]{2,3}([_-][A-Za-z0-9]{2,8}){0,2}$"),
        ["channel"] = Rx(@"^([A-Za-z0-9._-]{1,64})?$"),
        ["launchexp"] = Rx(@"^[A-Za-z0-9_-]{0,32}$"),
    };
    private static readonly string[] CanonKey = ["launchmode", "gameinfo", "launchtime", "placelauncherurl", "browsertrackerid", "robloxLocale", "gameLocale", "channel", "LaunchExp"];
    /// <summary>Cosmetic fields: a surprising value is dropped instead of blocking the launch.</summary>
    private static readonly HashSet<string> Optional = new(StringComparer.OrdinalIgnoreCase) { "robloxlocale", "gamelocale", "channel", "launchexp" };
    private static readonly Regex UnknownKey = Rx("^[A-Za-z][A-Za-z0-9_]{0,39}$");
    private static readonly Regex UnknownVal = Rx("^[A-Za-z0-9._~%-]{0,1024}$");
    private static Regex Rx(string p) => new(p, RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly HashSet<string> DeepHosts = new(StringComparer.OrdinalIgnoreCase) { "experiences", "navigation" };
    private static readonly HashSet<string> DeepQuery = new(StringComparer.OrdinalIgnoreCase) { "placeId", "gameInstanceId", "launchData", "code", "type", "linkCode", "accessCode", "userId", "referredByPlayerId" };
    private static readonly Regex DeepVal = Rx(@"^[A-Za-z0-9._-]{1,256}$");
    // real links use /Game/ (capital G), so match case-insensitively
    private static readonly Regex PlaceLauncherPath = new(@"^/game/[A-Za-z]{1,40}\.ashx$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <param name="strict">true: fields Halex doesn't know are dropped. false: they are passed on if their characters are harmless.
    /// Neither blocks the launch, so a new field added by Roblox can't stop everyone from playing.</param>
    public static LaunchRequest Parse(string raw, bool strict = true)
    {
        if (raw is null || raw.Length is 0 or > 8192) throw new UriException("bad length");
        if (raw.Any(c => c < 0x20 || c == 0x7F)) throw new UriException("control characters");

        if (raw.StartsWith("roblox-player:", StringComparison.OrdinalIgnoreCase)) return ParsePlayer(raw["roblox-player:".Length..], strict);
        if (raw.StartsWith("roblox://", StringComparison.OrdinalIgnoreCase)) return ParseDeep(raw, strict);
        throw new UriException("unsupported scheme");
    }

    private static LaunchRequest ParsePlayer(string body, bool strict)
    {
        var tokens = body.Split('+');
        if (tokens[0] != "1") throw new UriException("missing version token");
        var fields = new List<(string, string)>(); var dropped = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in tokens.Skip(1))
        {
            var i = t.IndexOf(':');
            if (i <= 0) throw new UriException($"malformed token");
            var key = t[..i]; var val = t[(i + 1)..];
            if (!UnknownKey.IsMatch(key)) throw new UriException($"malformed key '{Truncate(key)}'");
            if (!seen.Add(key)) throw new UriException($"duplicate key '{key}'");
            if (!Allowed.TryGetValue(key, out var rx))
            {
                if (!strict && UnknownVal.IsMatch(val)) fields.Add((key, val)); else dropped.Add(key);
                continue;
            }
            if (!rx.IsMatch(val)) { if (!Optional.Contains(key)) throw new UriException($"invalid value for '{key}'"); dropped.Add(key); continue; }
            fields.Add((CanonKey.First(c => c.Equals(key, StringComparison.OrdinalIgnoreCase)), val));
        }
        if (!seen.Contains("launchmode")) throw new UriException("launchmode required");
        long? place = null; var priv = false;
        if (fields.Any(f => f.Item1 == "launchmode" && f.Item2.Equals("play", StringComparison.OrdinalIgnoreCase)))
        {
            if (!seen.Contains("gameinfo")) throw new UriException("gameinfo required for play");
            if (!seen.Contains("launchtime")) throw new UriException("launchtime required");
        }
        var urlRaw = fields.FirstOrDefault(f => f.Item1 == "placelauncherurl").Item2;
        if (urlRaw is not null) { place = ValidateLauncherUrl(Uri.UnescapeDataString(urlRaw)); priv = Regex.IsMatch(Uri.UnescapeDataString(urlRaw), @"(?i)[?&](accessCode|linkCode)="); }
        return new("roblox-player", fields, null, place, priv) { Dropped = dropped };
    }

    /// <summary>https + host exactly roblox.com or a subdomain (EndsWith("roblox.com") alone would accept evilroblox.com).</summary>
    private static long? ValidateLauncherUrl(string decoded)
    {
        if (!Uri.TryCreate(decoded, UriKind.Absolute, out var u) || u.Scheme != "https") throw new UriException("placelauncherurl must be https");
        if (u.UserInfo.Length > 0 || !u.IsDefaultPort) throw new UriException("placelauncherurl userinfo/port not allowed");
        var h = u.IdnHost.ToLowerInvariant();
        if (h != "roblox.com" && !h.EndsWith(".roblox.com", StringComparison.Ordinal)) throw new UriException("placelauncherurl host not roblox.com");
        if (!PlaceLauncherPath.IsMatch(u.AbsolutePath)) throw new UriException("placelauncherurl path not allowed");
        foreach (var kv in u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var k = kv.Split('=')[0];
            if (!Regex.IsMatch(k, @"^[A-Za-z0-9_]{1,40}$")) throw new UriException("bad placelauncherurl query key");
        }
        foreach (var kv in u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = kv.Split('=', 2);
            if (p[0].Equals("placeId", StringComparison.OrdinalIgnoreCase) && p.Length == 2 && long.TryParse(p[1], out var id) && id > 0) return id;
        }
        return null;
    }

    private static LaunchRequest ParseDeep(string raw, bool strict)
    {
        // short form: roblox://placeId=123&launchData=... (no host, the query comes straight after the slashes)
        if (ShortDeep.IsMatch(raw))
        {
            var (sq, sp, spriv, sdrop) = DeepQueryOf(raw["roblox://".Length..].TrimEnd('/'), strict);
            return new("roblox", [], "roblox://" + string.Join('&', sq), sp, spriv) { Dropped = sdrop };
        }
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var u)) throw new UriException("bad deep link");
        if (!DeepHosts.Contains(u.Host) || u.UserInfo.Length > 0) throw new UriException("deep link host not allowed");
        if (!Regex.IsMatch(u.AbsolutePath, @"^/[A-Za-z0-9_/]{0,64}$")) throw new UriException("deep link path not allowed");
        var (q, place, priv, dropped) = DeepQueryOf(u.Query.TrimStart('?'), strict);
        var rebuilt = $"roblox://{u.Host.ToLowerInvariant()}{u.AbsolutePath}" + (q.Count > 0 ? "?" + string.Join('&', q) : "");
        return new("roblox", [], rebuilt, place, priv) { Dropped = dropped };
    }

    private static readonly Regex ShortDeep = new(@"^roblox://(placeId|userId)=\d{1,19}(&|/?$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static (List<string> Q, long? Place, bool Private, List<string> Dropped) DeepQueryOf(string query, bool strict)
    {
        var q = new List<string>(); long? place = null; var priv = false; var dropped = new List<string>();
        foreach (var kv in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = kv.Split('=', 2);
            var k = Uri.UnescapeDataString(p[0]); var v = p.Length == 2 ? Uri.UnescapeDataString(p[1]) : "";
            if (!UnknownKey.IsMatch(k)) throw new UriException("deep link query not allowed");
            if (k.Equals("launchData", StringComparison.OrdinalIgnoreCase))
            {
                // free-form text chosen by the game (often JSON): re-encoded, so only unreserved characters and % reach the command line
                if (v.Length > 1024 || v.Any(char.IsControl)) throw new UriException("deep link launchData not allowed");
                q.Add($"{k}={Uri.EscapeDataString(v)}"); continue;
            }
            if (!DeepQuery.Contains(k) && (strict || !DeepVal.IsMatch(v))) { dropped.Add(k); continue; }
            if (!DeepVal.IsMatch(v)) throw new UriException("deep link query not allowed");
            if (k.Equals("placeId", StringComparison.OrdinalIgnoreCase) && long.TryParse(v, out var id)) place = id;
            priv |= k.ToLowerInvariant() is "linkcode" or "accesscode" or "code";
            q.Add($"{k}={v}"); // charset-validated, safe to re-emit
        }
        return (q, place, priv, dropped);
    }

    private static string Truncate(string s) => s.Length > 40 ? s[..40] + "…" : s;
}
