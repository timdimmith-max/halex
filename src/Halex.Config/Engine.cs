using System.Text.Json.Nodes;

namespace Halex.Config;

/// <summary>
/// Friendly engine options. Every value maps to a client flag that exists in the current Roblox build
/// (verified by scanning the client binary 2026-12-17). Null / default = "leave Roblox's own value".
/// </summary>
public sealed class EngineSettings
{
    public string Renderer { get; set; } = "auto";   // auto | d3d11 | vulkan | opengl
    public int? FpsCap { get; set; }                 // 1..1000
    public int? Msaa { get; set; }                   // 1 (off), 2, 4, 8
    public int? QualityLevel { get; set; }           // 1..21 forces the graphics quality level
    public bool GrassOff { get; set; }
    public int? LodDistance { get; set; }            // CSG level-of-detail switching distance, 50..3000
    public bool DisableDpiScale { get; set; }        // render at native pixels on scaled displays
    public bool GraySky { get; set; }
    public bool PauseVoxelizer { get; set; }         // stops voxel lighting updates
    // Not on Roblox's flag allowlist: still written so they work again if Roblox re-allows them (FlagValidator.Allowlist)
    public bool ShowFps { get; set; }
    public int? PhysicsSendRate { get; set; }        // Hz, 5..120 (Roblox default 15)
    public int? Mtu { get; set; }                    // 576..1492 (Roblox default 1200)
    public int? ResendBuffer { get; set; }           // 64..4096 (Roblox default 512)
    public string? Preset { get; set; }              // last applied performance preset (informational)

    public bool IsDefault => Compile().Count == 0;
    public SortedDictionary<string, JsonNode> Compile() => EngineCompiler.Compile(this);
}

public sealed record EnginePreset(string Id, string Name, string Description, EngineSettings Settings);

public static class EngineCompiler
{
    public static readonly string[] Renderers = ["auto", "d3d11", "vulkan", "opengl"];
    public static readonly int[] MsaaValues = [1, 2, 4, 8];

    private static int Clamp(int v, int lo, int hi) => Math.Clamp(v, lo, hi);

    public static SortedDictionary<string, JsonNode> Compile(EngineSettings e)
    {
        var d = new SortedDictionary<string, JsonNode>(StringComparer.Ordinal);
        switch (e.Renderer)
        {
            case "d3d11": d["FFlagDebugGraphicsPreferD3D11"] = true; break;
            case "vulkan": d["FFlagDebugGraphicsPreferVulkan"] = true; break;
            case "opengl": d["FFlagDebugGraphicsPreferOpenGL"] = true; break;
        }
        if (e.FpsCap is { } f) d["DFIntTaskSchedulerTargetFps"] = (long)Clamp(f, 1, 1000);
        if (e.Msaa is { } m && MsaaValues.Contains(m)) d["FIntDebugForceMSAASamples"] = (long)m;
        if (e.QualityLevel is { } q) d["DFIntDebugFRMQualityLevelOverride"] = (long)Clamp(q, 1, 21);
        if (e.GrassOff) { d["FIntFRMMinGrassDistance"] = 0L; d["FIntFRMMaxGrassDistance"] = 0L; }
        if (e.LodDistance is { } l)
        {
            var v = Clamp(l, 50, 3000);
            d["DFIntCSGLevelOfDetailSwitchingDistance"] = (long)v;
            d["DFIntCSGLevelOfDetailSwitchingDistanceL12"] = (long)v * 2; // keep the default 250/500/750/1000 ordering
            d["DFIntCSGLevelOfDetailSwitchingDistanceL23"] = (long)v * 3;
            d["DFIntCSGLevelOfDetailSwitchingDistanceL34"] = (long)v * 4;
        }
        if (e.DisableDpiScale) d["DFFlagDisableDPIScale"] = true;
        if (e.GraySky) d["FFlagDebugSkyGray"] = true;
        if (e.PauseVoxelizer) d["DFFlagDebugPauseVoxelizer"] = true;
        if (e.ShowFps) d["FFlagDebugDisplayFPS"] = true;
        if (e.PhysicsSendRate is { } p) d["DFIntS2PhysicsSenderRate"] = (long)Clamp(p, 5, 120);
        if (e.Mtu is { } mtu) d["DFIntRakNetMtuValue1InBytes"] = (long)Clamp(mtu, 576, 1492);
        if (e.ResendBuffer is { } r) d["FIntRakNetResendBufferArrayLength"] = (long)Clamp(r, 64, 4096);
        return d;
    }

    public static readonly IReadOnlyList<EnginePreset> Presets =
    [
        new("lowEnd", "Low-end PC", "Lighter rendering: Direct3D 11, lowest quality level, no MSAA, no grass, frozen voxel lighting, short LOD distance.",
            new() { Renderer = "d3d11", PauseVoxelizer = true, Msaa = 1, QualityLevel = 1, GrassOff = true, LodDistance = 100, Preset = "lowEnd" }),
        new("balanced", "Balanced", "Direct3D 11 and no grass, with Roblox's own quality settings.",
            new() { Renderer = "d3d11", GrassOff = true, Preset = "balanced" }),
        new("maxFps", "Max FPS", "Lowest quality level, no MSAA, no grass, plain sky, short LOD distance. Raise the cap itself in Roblox: Settings → Maximum Frame Rate.",
            new() { Renderer = "d3d11", GraySky = true, PauseVoxelizer = true, Msaa = 1, QualityLevel = 1, GrassOff = true, LodDistance = 150, Preset = "maxFps" }),
        new("quality", "Quality", "Direct3D 11, 4x MSAA, long LOD distance.",
            new() { Renderer = "d3d11", Msaa = 4, LodDistance = 500, Preset = "quality" }),
    ];

    public static EngineSettings Clone(EngineSettings e) => new()
    {
        Renderer = e.Renderer, FpsCap = e.FpsCap, Msaa = e.Msaa, QualityLevel = e.QualityLevel, GrassOff = e.GrassOff, LodDistance = e.LodDistance,
        DisableDpiScale = e.DisableDpiScale, GraySky = e.GraySky, PauseVoxelizer = e.PauseVoxelizer,
        ShowFps = e.ShowFps, PhysicsSendRate = e.PhysicsSendRate, Mtu = e.Mtu, ResendBuffer = e.ResendBuffer, Preset = e.Preset,
    };
}
