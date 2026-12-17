using System.Security.Cryptography;
using System.Text.Json;
using Halex.Config;

namespace Halex.Core;

/// <summary>Content-addressed package store (name = manifest MD5). SHA-256 index detects at-rest corruption on reuse.</summary>
public sealed class PackageCache(string dir)
{
    private readonly string _index = Path.Combine(dir, "index.json");
    private readonly object _l = new();

    private Dictionary<string, string> Load()
    {
        try { return File.Exists(_index) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_index)) ?? [] : []; }
        catch (JsonException) { return []; }
    }

    public string? TryGet(string md5)
    {
        var f = Path.Combine(dir, md5 + ".zip");
        if (!File.Exists(f)) return null;
        string? want;
        lock (_l) want = Load().GetValueOrDefault(md5);
        if (want is null) return null;
        string got;
        using (var s = File.OpenRead(f)) got = Convert.ToHexStringLower(SHA256.HashData(s));
        if (got == want) return f;
        File.Delete(f); // corrupt at rest: re-download
        return null;
    }

    public string Add(string verifiedFile, string md5)
    {
        Directory.CreateDirectory(dir);
        string sha;
        using (var s = File.OpenRead(verifiedFile)) sha = Convert.ToHexStringLower(SHA256.HashData(s));
        var dest = Path.Combine(dir, md5 + ".zip");
        File.Move(verifiedFile, dest, true);
        lock (_l)
        {
            var idx = Load(); idx[md5] = sha;
            ConfigStore<Settings>.WriteAtomic(_index, JsonSerializer.Serialize(idx));
        }
        return dest;
    }

    public long SizeBytes() => Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*.zip").Sum(f => new FileInfo(f).Length) : 0;

    public void Clear()
    {
        if (!Directory.Exists(dir)) return;
        foreach (var f in Directory.EnumerateFiles(dir)) try { File.Delete(f); } catch (IOException) { }
    }

    /// <summary>Drop cached packages not referenced by any kept version's manifest.</summary>
    public void Prune(IReadOnlySet<string> keepMd5)
    {
        if (!Directory.Exists(dir)) return;
        foreach (var f in Directory.EnumerateFiles(dir, "*.zip"))
            if (!keepMd5.Contains(Path.GetFileNameWithoutExtension(f))) try { File.Delete(f); } catch (IOException) { }
    }
}
