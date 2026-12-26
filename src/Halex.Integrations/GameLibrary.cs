using System.Text.Json;

namespace Halex.Integrations;

/// <summary>What Play History shows about games, remembered on disk so the page is complete at once and works offline. Player counts are never stored.</summary>
public sealed class GameLibrary(RobloxWebClient web, string dir)
{
    public sealed record Known(string Name, long RootPlaceId);
    private sealed class Data { public Dictionary<long, long> Universes { get; set; } = []; public Dictionary<long, Known> Games { get; set; } = []; }

    private static readonly TimeSpan IconAge = TimeSpan.FromDays(7);
    private readonly string _file = Path.Combine(dir, "games.json");
    private readonly Data _d = Read(Path.Combine(dir, "games.json"));

    private static Data Read(string f)
    {
        try { return JsonSerializer.Deserialize<Data>(File.ReadAllText(f)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); } // only a cache
    }

    public long? UniverseOf(long place) => _d.Universes.TryGetValue(place, out var u) ? u : null;
    public Known? Game(long universe) => _d.Games.GetValueOrDefault(universe);
    public string IconFile(long universe) => Path.Combine(dir, universe + ".png");

    /// <summary>Fill in whatever is missing and return the current player counts.</summary>
    public async Task<IReadOnlyDictionary<long, long>> RefreshAsync(IReadOnlyCollection<long> places, CancellationToken ct)
    {
        foreach (var p in places.Where(p => !_d.Universes.ContainsKey(p)).ToList()) if (await web.UniverseOfAsync(p, ct) is { } u) _d.Universes[p] = u;
        var ids = places.Select(UniverseOf).OfType<long>().Distinct().Take(50).ToList();
        if (ids.Count == 0) return new Dictionary<long, long>();
        var stats = await web.StatsAsync(ids, ct);
        foreach (var s in stats) _d.Games[s.UniverseId] = new(s.Name, s.RootPlaceId);
        var old = ids.Where(i => DateTime.UtcNow - File.GetLastWriteTimeUtc(IconFile(i)) > IconAge).ToList(); // a missing file counts as very old
        var icons = old.Count == 0 ? new Dictionary<long, byte[]>() : await web.IconsAsync(old, ct);
        ct.ThrowIfCancellationRequested(); // history was cleared meanwhile: don't write it back
        try
        {
            Directory.CreateDirectory(dir);
            foreach (var (id, png) in icons) await File.WriteAllBytesAsync(IconFile(id), png, ct);
            await File.WriteAllTextAsync(_file, JsonSerializer.Serialize(_d), ct);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return stats.ToDictionary(s => s.UniverseId, s => s.Playing);
    }

    /// <summary>The cache says which games were played, so it goes when the history goes.</summary>
    public void Clear() { _d.Universes.Clear(); _d.Games.Clear(); try { Directory.Delete(dir, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
}
