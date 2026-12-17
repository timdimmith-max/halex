using System.Text.Json;
using Halex.Config;

namespace Halex.Core;

public static class FlagWriter
{
    public static string PathFor(string versionDir) => Path.Combine(versionDir, "ClientSettings", "ClientAppSettings.json");

    /// <summary>Deterministic, atomic. Empty map removes the file (vanilla). A pre-existing foreign file is backed up once.</summary>
    public static void Write(string versionDir, IReadOnlyDictionary<string, string> wire)
    {
        var path = PathFor(versionDir);
        if (wire.Count == 0) { if (File.Exists(path)) File.Delete(path); return; }
        var bak = path + ".halex-orig";
        if (File.Exists(path) && !File.Exists(bak)) File.Copy(path, bak);
        var sorted = new SortedDictionary<string, string>(wire.ToDictionary(k => k.Key, k => k.Value), StringComparer.Ordinal);
        var text = JsonSerializer.Serialize(sorted, Json.Options);
        if (File.Exists(path) && File.ReadAllText(path) == text) return; // unchanged: no disk write on repeat launches
        ConfigStore<Settings>.WriteAtomic(path, text);
    }
}
