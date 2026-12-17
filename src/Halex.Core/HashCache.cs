using System.Security.Cryptography;
using System.Text.Json;
using Halex.Config;

namespace Halex.Core;

/// <summary>SHA-256 per file keyed by (path, size, mtime): repeat launches skip re-reading unchanged files.</summary>
public sealed class HashCache(string path)
{
    private sealed record Entry(long Size, long Ticks, string Sha);
    private Dictionary<string, Entry>? _map;
    private bool _dirty;
    private readonly object _l = new();

    private Dictionary<string, Entry> Map()
    {
        if (_map is not null) return _map;
        try { _map = File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(path)) ?? [] : []; }
        catch (JsonException) { _map = []; }
        return _map;
    }

    public string Get(string file)
    {
        var fi = new FileInfo(file); var key = fi.FullName.ToLowerInvariant();
        lock (_l)
        {
            if (Map().TryGetValue(key, out var e) && e.Size == fi.Length && e.Ticks == fi.LastWriteTimeUtc.Ticks) return e.Sha;
        }
        string sha;
        using (var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) sha = Convert.ToHexStringLower(SHA256.HashData(s));
        fi.Refresh();
        lock (_l) { Map()[key] = new(fi.Length, fi.LastWriteTimeUtc.Ticks, sha); _dirty = true; }
        return sha;
    }

    public void Forget(string file) { lock (_l) { if (Map().Remove(new FileInfo(file).FullName.ToLowerInvariant())) _dirty = true; } }

    public void Save()
    {
        lock (_l)
        {
            if (!_dirty || _map is null) return;
            if (_map.Count > 50_000) _map.Clear(); // bounded
            ConfigStore<Settings>.WriteAtomic(path, JsonSerializer.Serialize(_map));
            _dirty = false;
        }
    }
}
