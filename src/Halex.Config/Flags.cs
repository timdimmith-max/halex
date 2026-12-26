using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Halex.Config;

public enum Severity { Warning, Error }
public sealed record FlagIssue(string Flag, Severity Severity, string Message);

public static partial class FlagValidator
{
    public const int MaxRawBytes = 256 * 1024;

    // prefix -> kind. Order matters (longest first).
    private static readonly (string Prefix, char Kind)[] Prefixes =
        [("DFFlag", 'b'), ("SFFlag", 'b'), ("FFlag", 'b'), ("DFInt", 'i'), ("FInt", 'i'), ("DFLog", 'i'), ("FLog", 'i'), ("DFString", 's'), ("FString", 's')];

    /// <summary>Flags Halex refuses to write: anything aimed at anti-cheat/integrity (SECURITY P-3/P-4).</summary>
    [GeneratedRegex("(?i)hyperion|byfron|anti-?tamper|anti-?cheat|integrity|bypass")]
    private static partial Regex Denied();

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]{2,127}$")]
    private static partial Regex NameRx();

    /// <summary>Pairs that must not both be enabled.</summary>
    public static readonly string[][] ConflictGroups =
        [["FFlagDebugGraphicsPreferD3D11", "FFlagDebugGraphicsPreferVulkan", "FFlagDebugGraphicsPreferOpenGL"]];

    /// <summary>
    /// Flags the Roblox client accepts from ClientAppSettings.json; everything else is silently ignored.
    /// Source: devforum.roblox.com/t/3966569 (read 2026-12-25). Roblox can change this list at any time.
    /// </summary>
    public static readonly IReadOnlySet<string> Allowlist = new HashSet<string>(StringComparer.Ordinal)
    {
        "DFIntCSGLevelOfDetailSwitchingDistance", "DFIntCSGLevelOfDetailSwitchingDistanceL12", "DFIntCSGLevelOfDetailSwitchingDistanceL23", "DFIntCSGLevelOfDetailSwitchingDistanceL34",
        "FFlagHandleAltEnterFullscreenManually", "DFFlagTextureQualityOverrideEnabled", "DFIntTextureQualityOverride", "FIntDebugForceMSAASamples", "DFFlagDisableDPIScale",
        "FFlagDebugGraphicsPreferD3D11", "FFlagDebugSkyGray", "DFFlagDebugPauseVoxelizer", "DFIntDebugFRMQualityLevelOverride", "FIntFRMMaxGrassDistance", "FIntFRMMinGrassDistance",
        "FFlagDebugGraphicsPreferVulkan", "FFlagDebugGraphicsPreferOpenGL", "FIntGrassMovementReducedMotionFactor",
    };

    public static char? KindOf(string name)
    {
        foreach (var (p, k) in Prefixes) if (name.StartsWith(p, StringComparison.Ordinal)) return k;
        return null;
    }

    public static IReadOnlyList<FlagIssue> Validate(string name, FlagEntry e)
    {
        var l = new List<FlagIssue>();
        if (!NameRx().IsMatch(name)) { l.Add(new(name, Severity.Error, "invalid flag name")); return l; }
        if (Denied().IsMatch(name)) l.Add(new(name, Severity.Error, "refused: flag targets client integrity/anti-cheat"));
        var kind = KindOf(name);
        if (kind is null) { l.Add(new(name, Severity.Error, "unknown prefix (expect FFlag/DFFlag/SFFlag/FInt/DFInt/FLog/DFLog/FString/DFString)")); return l; }
        if (e.Value is not JsonValue v) { l.Add(new(name, Severity.Error, "value must be bool, integer or string")); return l; }
        var ok = kind switch
        {
            'b' => v.TryGetValue<bool>(out _) || (v.TryGetValue<string>(out var bs) && bool.TryParse(bs, out _)),
            'i' => v.TryGetValue<long>(out _) || (v.TryGetValue<string>(out var ns) && long.TryParse(ns, out _)),
            _ => v.TryGetValue<string>(out _),
        };
        if (!ok) l.Add(new(name, Severity.Error, kind == 'b' ? "expected bool" : kind == 'i' ? "expected integer" : "expected string"));
        return l;
    }

    public static IReadOnlyList<FlagIssue> ValidateAll(IReadOnlyDictionary<string, FlagEntry> flags)
    {
        var l = flags.SelectMany(kv => Validate(kv.Key, kv.Value)).ToList();
        foreach (var g in ConflictGroups)
        {
            var on = g.Where(n => flags.TryGetValue(n, out var f) && f.Enabled && IsTrue(f.Value)).ToList();
            if (on.Count > 1) l.Add(new(on[0], Severity.Error, $"conflicting flags enabled: {string.Join(", ", on)}"));
        }
        return l;
    }

    public static bool IsTrue(JsonNode? n) =>
        n is JsonValue v && (v.TryGetValue<bool>(out var b) ? b : v.TryGetValue<string>(out var s) && bool.TryParse(s, out var b2) && b2);

    /// <summary>Parse a pasted flat key→value JSON blob. Throws FormatException with a readable message; never partially applies.</summary>
    public static Dictionary<string, FlagEntry> ParseRaw(string text, string source = "import")
    {
        if (System.Text.Encoding.UTF8.GetByteCount(text) > MaxRawBytes) throw new FormatException("JSON larger than 256 KB");
        JsonObject obj;
        try { obj = Json.Parse(text) as JsonObject ?? throw new FormatException("root must be an object"); }
        catch (System.Text.Json.JsonException e) { throw new FormatException(e.Message); }
        var d = new Dictionary<string, FlagEntry>(StringComparer.Ordinal);
        foreach (var (k, v) in obj)
        {
            if (v is not JsonValue) throw new FormatException($"{k}: value must be bool, number or string");
            d[k] = new FlagEntry { Value = v.DeepClone(), Source = source };
        }
        return d;
    }
}

public static class FlagWireFormat
{
    /// <summary>Client file form (verified against a real file): bools "True"/"False", everything else as string.</summary>
    public static string ToWire(JsonNode? n) => n is JsonValue v
        ? v.TryGetValue<bool>(out var b) ? (b ? "True" : "False")
        : v.TryGetValue<string>(out var s) ? (bool.TryParse(s, out var b2) ? (b2 ? "True" : "False") : s)
        : v.ToJsonString()
        : throw new ArgumentException("not a scalar");
}

public sealed record Preset(string Id, string Name, string Description, string Risk, IReadOnlyDictionary<string, object> Flags);

public static class Presets
{
    public static readonly IReadOnlyList<Preset> All =
    [
        // Only flags that are on the allowlist and in the client (scanned 2026-12-26). Roblox lists the texture-quality flags too, but the client no longer has them.
        new("potato", "Potato graphics", "The lowest Roblox allows: quality level 1, simplest shapes at any distance, no anti-aliasing, no grass, gray sky, frozen lighting. It looks bad on purpose.", "moderate",
            new Dictionary<string, object>
            {
                ["DFIntDebugFRMQualityLevelOverride"] = 1L, ["FIntDebugForceMSAASamples"] = 1L,
                ["FIntFRMMinGrassDistance"] = 0L, ["FIntFRMMaxGrassDistance"] = 0L,
                ["DFIntCSGLevelOfDetailSwitchingDistance"] = 0L, ["DFIntCSGLevelOfDetailSwitchingDistanceL12"] = 0L, ["DFIntCSGLevelOfDetailSwitchingDistanceL23"] = 0L, ["DFIntCSGLevelOfDetailSwitchingDistanceL34"] = 0L,
                ["FFlagDebugSkyGray"] = true, ["DFFlagDebugPauseVoxelizer"] = true,
            }),
        new("d3d11", "Prefer Direct3D 11", "Forces the D3D11 renderer.", "safe",
            new Dictionary<string, object> { ["FFlagDebugGraphicsPreferD3D11"] = true }),
        new("vulkan", "Prefer Vulkan", "Forces the Vulkan renderer. Conflicts with D3D11.", "moderate",
            new Dictionary<string, object> { ["FFlagDebugGraphicsPreferVulkan"] = true }),
        new("alt-enter", "Manual Alt+Enter fullscreen", "Handles Alt+Enter fullscreen toggling manually.", "safe",
            new Dictionary<string, object> { ["FFlagHandleAltEnterFullscreenManually"] = false }),
    ];

    public static JsonNode ToNode(object o) => o switch { bool b => JsonValue.Create(b), long l => JsonValue.Create(l), string s => JsonValue.Create(s), _ => throw new ArgumentException() };

    public static void Apply(FlagsFile f, Preset p)
    {
        foreach (var (k, v) in p.Flags) f.Flags[k] = new FlagEntry { Value = ToNode(v), Source = "preset:" + p.Id };
        if (!f.AppliedPresets.Contains(p.Id)) f.AppliedPresets.Add(p.Id);
    }

    /// <summary>Removes only flags this preset put there and the user hasn't re-sourced.</summary>
    public static void Unapply(FlagsFile f, Preset p)
    {
        foreach (var k in p.Flags.Keys)
            if (f.Flags.TryGetValue(k, out var e) && e.Source == "preset:" + p.Id) f.Flags.Remove(k);
        f.AppliedPresets.Remove(p.Id);
    }
}

public sealed record FlagSource(string Name, string Wire, string Source);

public static class ProfileResolver
{
    /// <summary>
    /// Layers, lowest to highest: engine settings → user flags → the one matching per-game profile.
    /// Exactly one profile applies: highest priority, ties → smallest id. Returns every effective flag with where it came from.
    /// If two layers pick conflicting flags (e.g. different renderers), the higher layer's choice wins and the lower one is dropped.
    /// </summary>
    public static IReadOnlyList<FlagSource> Explain(FlagsFile baseFlags, IEnumerable<Profile> profiles, long? placeId, bool includeEngine = true)
    {
        var p = placeId is { } id
            ? profiles.Where(x => x.Enabled && x.Match.PlaceIds.Contains(id))
                      .OrderByDescending(x => x.Priority).ThenBy(x => x.Id, StringComparer.Ordinal).FirstOrDefault()
            : null;
        var merged = new Dictionary<string, (JsonNode? V, string Src, int Layer)>(StringComparer.Ordinal);
        if (includeEngine) foreach (var (k, v) in baseFlags.Engine.Compile()) merged[k] = (v, "engine", 0);
        foreach (var (k, v) in baseFlags.Flags.Where(kv => kv.Value.Enabled && kv.Value.Value is JsonValue)) merged[k] = (v.Value, v.Source, 1);
        if (p is not null)
        {
            foreach (var r in p.Removals) merged.Remove(r);
            foreach (var (k, v) in p.Overrides) { if (v.Enabled && v.Value is JsonValue) merged[k] = (v.Value, "profile:" + p.Id, 2); else merged.Remove(k); }
        }
        foreach (var g in FlagValidator.ConflictGroups)
        {
            var on = g.Where(n => merged.TryGetValue(n, out var m) && FlagValidator.IsTrue(m.V)).ToList();
            if (on.Count < 2) continue;
            var top = on.Max(n => merged[n].Layer);
            foreach (var n in on.Where(n => merged[n].Layer < top)) merged.Remove(n);
        }
        return merged.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => new FlagSource(kv.Key, FlagWireFormat.ToWire(kv.Value.V), kv.Value.Src)).ToList();
    }

    public static SortedDictionary<string, string> Resolve(FlagsFile baseFlags, IEnumerable<Profile> profiles, long? placeId, bool includeEngine = true)
    {
        var res = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var f in Explain(baseFlags, profiles, placeId, includeEngine)) res[f.Name] = f.Wire;
        return res;
    }
}
