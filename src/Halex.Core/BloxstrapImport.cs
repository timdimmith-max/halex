using System.Text.Json.Nodes;
using Halex.Config;

namespace Halex.Core;

public sealed record BloxstrapFound(string Dir, IReadOnlyDictionary<string, FlagEntry> Flags, int SkippedFlags, IReadOnlyList<string> ModFiles, bool Discord);

/// <summary>One-time copy of flags, content mods and the Discord switch from Bloxstrap or a fork. Reads only; never changes the source.</summary>
public static class BloxstrapImport
{
    public const string PackId = "bloxstrap-import";
    public static string DefaultDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Bloxstrap");

    /// <returns>null when there is nothing to import.</returns>
    public static BloxstrapFound? Scan(string dir)
    {
        var mods = Path.Combine(dir, "Modifications");
        var flags = new Dictionary<string, FlagEntry>(StringComparer.Ordinal); var skipped = 0;
        try
        {
            var f = Path.Combine(mods, "ClientSettings", "ClientAppSettings.json");
            if (File.Exists(f))
                foreach (var (k, e) in FlagValidator.ParseRaw(File.ReadAllText(f), "bloxstrap"))
                    if (FlagValidator.Validate(k, e).Any(i => i.Severity == Severity.Error)) skipped++; else flags[k] = e;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { }

        var files = !Directory.Exists(mods) ? [] : Directory.EnumerateFiles(mods, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(mods, f)).Where(rel => ModEngine.Reject(Path.Combine(mods, rel), rel) is null).ToList();

        var discord = false;
        try
        {
            var s = Path.Combine(dir, "Settings.json");
            discord = File.Exists(s) && JsonNode.Parse(File.ReadAllText(s)) is JsonObject o && FlagValidator.IsTrue(o["UseDiscordRichPresence"]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }

        return flags.Count == 0 && files.Count == 0 && !discord ? null : new(dir, flags, skipped, files, discord);
    }

    /// <summary>Flags the user already set in Halex are kept. Mods land in one pack, switched on.</summary>
    public static void Apply(BloxstrapFound found, AppHost h)
    {
        foreach (var (k, e) in found.Flags) h.Flags.Flags.TryAdd(k, e);
        h.SaveFlags();
        if (found.Discord) { h.Settings.Integrations.DiscordRpc.Enabled = true; h.SaveSettings(); }
        if (found.ModFiles.Count == 0) return;
        var pack = Path.Combine(h.Paths.Mods, PackId);
        foreach (var rel in found.ModFiles)
        {
            var dst = Path.Combine(pack, rel); Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            File.Copy(Path.Combine(found.Dir, "Modifications", rel), dst, true);
        }
        ModPackIO.WriteMeta(pack, new PackMeta { Name = "Imported from Bloxstrap" });
        new ModEngine(h.Paths, h.Mods, h.SaveMods).SyncPacks();
        lock (h.Mods) h.Mods.Packs.First(p => p.Id == PackId).Enabled = true;
        h.SaveMods();
    }
}
