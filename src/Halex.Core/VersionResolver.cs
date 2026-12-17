using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Halex.Core;

public sealed record ResolvedVersion(string Guid, string Channel, bool FromFallbackChannel);

/// <summary>Latest-version lookup (verified live 2026-12-17). Default channel is "LIVE"; other names 401 for anonymous clients.</summary>
public sealed partial class VersionResolver(HttpClient http, IReadOnlyList<string>? hosts = null)
{
    private readonly IReadOnlyList<string> _hosts = hosts ?? ["https://clientsettingscdn.roblox.com", "https://clientsettings.roblox.com"];

    [GeneratedRegex("^version-[0-9a-f]{16}$")] private static partial Regex GuidRx();

    public static string ChannelPrefix(string channel) => channel.Equals("LIVE", StringComparison.OrdinalIgnoreCase) ? "" : $"channel/{channel}/";

    public async Task<ResolvedVersion> ResolveAsync(string channel, bool fallbackToLive, CancellationToken ct)
    {
        try { return new(await QueryAsync(channel, ct), channel, false); }
        catch (DownloadException) when (fallbackToLive && !channel.Equals("LIVE", StringComparison.OrdinalIgnoreCase))
        {
            return new(await QueryAsync("LIVE", ct), "LIVE", true);
        }
    }

    private async Task<string> QueryAsync(string channel, CancellationToken ct)
    {
        var path = "/v2/client-version/WindowsPlayer" + (channel.Equals("LIVE", StringComparison.OrdinalIgnoreCase) ? "" : $"/channel/{channel}");
        Exception? last = null;
        foreach (var h in _hosts)
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(20));
                using var res = await http.GetAsync(h + path, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
                    throw new DownloadException("HLX-VER-401", $"channel '{channel}' not available ({(int)res.StatusCode})");
                res.EnsureSuccessStatusCode();
                var body = await res.Content.ReadAsStringAsync(cts.Token);
                if (body.Length > 1 << 20) throw new DownloadException("HLX-VER-002", "oversized version response");
                using var doc = JsonDocument.Parse(body);
                var g = doc.RootElement.GetProperty("clientVersionUpload").GetString() ?? "";
                if (!GuidRx().IsMatch(g)) throw new DownloadException("HLX-VER-003", "unexpected version format");
                return g;
            }
            catch (DownloadException) { throw; } // definitive answer from the API; don't try the sibling host
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException) { last = e; }
        }
        throw new DownloadException("HLX-VER-001", "version lookup failed on all hosts", last);
    }
}
