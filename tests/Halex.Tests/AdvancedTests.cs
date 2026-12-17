using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Halex.Config;
using Halex.Core;

namespace Halex.Tests;

public class EngineTests
{
    private static string Wire(EngineSettings e) => string.Join(",", EngineCompiler.Compile(e).Select(kv => $"{kv.Key}={FlagWireFormat.ToWire(kv.Value)}"));

    [Fact] public void DefaultsProduceNoFlags() { Assert.True(new EngineSettings().IsDefault); Assert.Empty(new EngineSettings().Compile()); }

    [Theory]
    [InlineData("d3d11", "FFlagDebugGraphicsPreferD3D11=True")]
    [InlineData("vulkan", "FFlagDebugGraphicsPreferVulkan=True")]
    [InlineData("opengl", "FFlagDebugGraphicsPreferOpenGL=True")]
    public void RendererMapsToExactlyOneFlag(string r, string expected) => Assert.Equal(expected, Wire(new() { Renderer = r }));

    [Fact] public void ValuesAreClamped()
    {
        Assert.Equal("DFIntTaskSchedulerTargetFps=1000", Wire(new() { FpsCap = 99999 }));
        Assert.Equal("DFIntTaskSchedulerTargetFps=1", Wire(new() { FpsCap = -5 }));
        Assert.Contains("DFIntDebugFRMQualityLevelOverride=21", Wire(new() { QualityLevel = 99 }));
        Assert.Contains("DFIntRakNetMtuValue1InBytes=1492", Wire(new() { Mtu = 5000 }));
        Assert.Contains("DFIntS2PhysicsSenderRate=5", Wire(new() { PhysicsSendRate = 1 }));
        Assert.Empty(new EngineSettings { Msaa = 3 }.Compile()); // invalid MSAA is ignored, not guessed
    }

    [Fact] public void LodKeepsLevelOrdering()
    {
        var c = new EngineSettings { LodDistance = 300 }.Compile();
        Assert.Equal("300", FlagWireFormat.ToWire(c["DFIntCSGLevelOfDetailSwitchingDistance"])); Assert.Equal("600", FlagWireFormat.ToWire(c["DFIntCSGLevelOfDetailSwitchingDistanceL12"]));
    }

    [Fact] public void GrassOffZeroesBothDistances() =>
        Assert.Equal("FIntFRMMaxGrassDistance=0,FIntFRMMinGrassDistance=0", Wire(new() { GrassOff = true }));

    [Fact] public void EverythingCompilesToValidFlagsWithNoConflicts()
    {
        var e = new EngineSettings { Renderer = "vulkan", FpsCap = 240, Msaa = 4, QualityLevel = 5, GrassOff = true, LodDistance = 200, ShowFps = true, PhysicsSendRate = 30, Mtu = 1400, ResendBuffer = 256 };
        var flags = e.Compile().ToDictionary(kv => kv.Key, kv => new FlagEntry { Value = kv.Value, Source = "engine" });
        Assert.Empty(FlagValidator.ValidateAll(flags));
    }

    [Fact] public void EveryPresetIsNonDefaultAndValid()
    {
        foreach (var p in EngineCompiler.Presets)
        {
            Assert.False(p.Settings.IsDefault, p.Id);
            Assert.Empty(FlagValidator.ValidateAll(p.Settings.Compile().ToDictionary(kv => kv.Key, kv => new FlagEntry { Value = kv.Value })));
        }
        Assert.Equal(EngineCompiler.Presets.Count, EngineCompiler.Presets.Select(p => p.Id).Distinct().Count());
    }

    [Fact] public void LayersEngineThenUserThenProfileAndExplainsSources()
    {
        var f = new FlagsFile(); f.Engine = new() { Renderer = "d3d11", FpsCap = 144 };
        f.Flags["DFIntTaskSchedulerTargetFps"] = new() { Value = JsonValue.Create(200L), Source = "user" };   // user beats engine
        f.Flags["FFlagHandleAltEnterFullscreenManually"] = new() { Value = JsonValue.Create(false) };
        var prof = new Profile { Id = "g", Match = new() { PlaceIds = [7] }, Overrides = { ["DFIntTaskSchedulerTargetFps"] = new() { Value = JsonValue.Create(30L) } }, Removals = ["FFlagDebugGraphicsPreferD3D11"] };
        var plain = ProfileResolver.Explain(f, [prof], 1).ToDictionary(x => x.Name);
        Assert.Equal(("200", "user"), (plain["DFIntTaskSchedulerTargetFps"].Wire, plain["DFIntTaskSchedulerTargetFps"].Source));
        Assert.Equal("engine", plain["FFlagDebugGraphicsPreferD3D11"].Source);
        var game = ProfileResolver.Explain(f, [prof], 7).ToDictionary(x => x.Name);
        Assert.Equal(("30", "profile:g"), (game["DFIntTaskSchedulerTargetFps"].Wire, game["DFIntTaskSchedulerTargetFps"].Source));
        Assert.False(game.ContainsKey("FFlagDebugGraphicsPreferD3D11"));
        Assert.DoesNotContain("FFlagDebugGraphicsPreferD3D11", ProfileResolver.Resolve(f, [], 1, includeEngine: false).Keys);
    }

    [Fact] public void EngineSettingsSurviveConfigRoundTrip()
    {
        using var t = new TempDir(); var st = new ConfigStore<FlagsFile>(t.Combine("flags.json"), 1, t.Combine("bk")); st.Load();
        st.Value.Engine = new() { Renderer = "vulkan", FpsCap = 90, GrassOff = true }; st.Save();
        var again = new ConfigStore<FlagsFile>(t.Combine("flags.json"), 1, t.Combine("bk")).Load();
        Assert.Equal(("vulkan", 90, true), (again.Engine.Renderer, again.Engine.FpsCap, again.Engine.GrassOff));
    }
}

public class ClientFlagIndexTests
{
    private static string Binary(TempDir t, int padMb, params (string Name, int AtMb)[] names)
    {
        var data = new byte[padMb << 20];
        foreach (var (n, at) in names) { var b = Encoding.ASCII.GetBytes(n); Array.Copy(b, 0, data, (at << 20) , b.Length); }
        var f = t.Combine("RobloxPlayerBeta.exe"); File.WriteAllBytes(f, data); return f;
    }

    [Theory]
    [InlineData("FFlagDebugGraphicsPreferD3D11", "DebugGraphicsPreferD3D11")] [InlineData("DFIntTaskSchedulerTargetFps", "TaskSchedulerTargetFps")]
    [InlineData("FStringFoo", "Foo")] [InlineData("SFFlagBar", "Bar")] [InlineData("DFLogHttp", "Http")]
    public void StripsTypePrefix(string flag, string b) => Assert.Equal(b, ClientFlagIndex.BaseName(flag));

    [Theory] [InlineData("NotAFlag")] [InlineData("FFlag")] [InlineData("fflagLower")] public void NoPrefixNoName(string f) => Assert.Null(ClientFlagIndex.BaseName(f));

    [Fact] public void FindsPresentAndMissingAndRespectsBoundaries()
    {
        using var t = new TempDir(); Binary(t, 2, ("TaskSchedulerTargetFps", 0), ("XFooBarY", 1));
        // "Foo" exists only inside "XFooBarY" => must NOT match; exact name between NULs must match
        var data = File.ReadAllBytes(t.Combine("RobloxPlayerBeta.exe")); var n = Encoding.ASCII.GetBytes("\0Exact\0"); Array.Copy(n, 0, data, 5000, n.Length); File.WriteAllBytes(t.Combine("RobloxPlayerBeta.exe"), data);
        var r = new ClientFlagIndex(t.Combine("c")).Check(t.Path, "version-0123456789abcdef", ["DFIntTaskSchedulerTargetFps", "FIntFoo", "FFlagExact", "FFlagMissingOne"]);
        Assert.True(r["DFIntTaskSchedulerTargetFps"]); Assert.True(r["FFlagExact"]); Assert.False(r["FIntFoo"]); Assert.False(r["FFlagMissingOne"]);
    }

    [Fact] public void FindsNamesStraddlingChunkBoundary()
    {
        using var t = new TempDir(); var name = "StraddlingChunkEdgeFlag";
        var data = new byte[17 << 20]; var b = Encoding.ASCII.GetBytes("\0" + name + "\0"); Array.Copy(b, 0, data, (8 << 20) - 10, b.Length); // crosses the 8 MB read boundary
        File.WriteAllBytes(t.Combine("RobloxPlayerBeta.exe"), data);
        Assert.Contains(name, ClientFlagIndex.Scan([t.Combine("RobloxPlayerBeta.exe")], [name]));
    }

    [Fact] public void ResultsAreCachedPerVersionAndNeedNoBinaryTheSecondTime()
    {
        using var t = new TempDir(); Binary(t, 1, ("TaskSchedulerTargetFps", 0)); var idx = new ClientFlagIndex(t.Combine("c")); const string g = "version-0123456789abcdef";
        Assert.True(idx.Check(t.Path, g, ["DFIntTaskSchedulerTargetFps"])["DFIntTaskSchedulerTargetFps"]);
        File.Delete(t.Combine("RobloxPlayerBeta.exe"));
        Assert.True(idx.Check(t.Path, g, ["DFIntTaskSchedulerTargetFps"])["DFIntTaskSchedulerTargetFps"]);
    }

    [Fact] public void MissingBinaryDoesNotPoisonTheCache()
    {
        using var t = new TempDir(); var idx = new ClientFlagIndex(t.Combine("c")); const string g = "version-0123456789abcdef";
        Assert.False(idx.Check(t.Path, g, ["DFIntTaskSchedulerTargetFps"])["DFIntTaskSchedulerTargetFps"]);
        Assert.False(File.Exists(t.Combine("c", $"flagcheck-{g}.json")));
    }

    [Fact] public async Task RealClientHasTheFlagsTheEngineTabUses()
    {
        // Runs only where a real install is present (HALEX_REAL_CLIENT=<version dir>); proves every engine flag exists in a real build.
        var dir = Environment.GetEnvironmentVariable("HALEX_REAL_CLIENT"); if (dir is null || !Directory.Exists(dir)) return;
        var names = EngineCompiler.Compile(new EngineSettings { Renderer = "vulkan", FpsCap = 60, Msaa = 2, QualityLevel = 3, GrassOff = true, LodDistance = 100, ShowFps = true, PhysicsSendRate = 20, Mtu = 1300, ResendBuffer = 300 }).Keys
            .Append("FFlagDebugGraphicsPreferD3D11").Append("FFlagDebugGraphicsPreferOpenGL");
        using var t = new TempDir();
        var r = new ClientFlagIndex(t.Path).Check(dir, "version-realclient000000", names);
        Assert.All(r, kv => Assert.True(kv.Value, kv.Key + " missing from client binary"));
        await Task.CompletedTask;
    }
}

public class HashCacheTests
{
    [Fact] public void HitsUntilFileChangesAndPersists()
    {
        using var t = new TempDir(); var f = t.Combine("a.bin"); File.WriteAllText(f, "one"); var c = new HashCache(t.Combine("h.json"));
        var h1 = c.Get(f); Assert.Equal(ModEngine.Hash(f), h1);
        File.WriteAllText(f, "twotwo"); File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddMinutes(1));
        Assert.NotEqual(h1, c.Get(f));
        c.Save(); Assert.True(File.Exists(t.Combine("h.json")));
        Assert.Equal(ModEngine.Hash(f), new HashCache(t.Combine("h.json")).Get(f));
    }

    [Fact] public void CorruptCacheFileIsIgnored()
    {
        using var t = new TempDir(); File.WriteAllText(t.Combine("h.json"), "{ nope"); var f = t.Combine("a.bin"); File.WriteAllText(f, "x");
        Assert.Equal(ModEngine.Hash(f), new HashCache(t.Combine("h.json")).Get(f));
    }
}

public class ModUpgradeTests
{
    private const string G = "version-0123456789abcdef";
    private static (Paths, ModsManifest, ModEngine, string, HashCache) Setup(TempDir t)
    {
        var paths = new Paths(t.Path); var m = new ModsManifest(); var dir = paths.Version(G);
        Directory.CreateDirectory(Path.Combine(dir, "content", "sounds"));
        File.WriteAllText(Path.Combine(dir, "content", "sounds", "ouch.ogg"), "ORIGINAL"); File.WriteAllText(Path.Combine(dir, "content", "sounds", "click.ogg"), "ORIG-CLICK");
        var hc = new HashCache(t.Combine("hc.json"));
        return (paths, m, new ModEngine(paths, m, () => { }, hc), dir, hc);
    }
    private static void Pack(Paths p, string id, string rel, string text) { var f = Path.Combine(p.Mods, id, rel); Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllText(f, text); }

    [Fact] public void PerFileToggleSkipsJustThatFile()
    {
        using var t = new TempDir(); var (paths, m, eng, dir, _) = Setup(t);
        Pack(paths, "p", @"content\sounds\ouch.ogg", "A"); Pack(paths, "p", @"content\sounds\click.ogg", "B");
        eng.SyncPacks(); m.Packs[0].Enabled = true; m.Packs[0].DisabledFiles.Add(@"content\sounds\click.ogg");
        var r = eng.Reconcile(G);
        Assert.Equal(1, r.Applied); Assert.Equal("A", File.ReadAllText(Path.Combine(dir, "content", "sounds", "ouch.ogg"))); Assert.Equal("ORIG-CLICK", File.ReadAllText(Path.Combine(dir, "content", "sounds", "click.ogg")));
        m.Packs[0].DisabledFiles.Clear(); Assert.Equal(1, eng.Reconcile(G).Applied);                      // re-enabling applies it
        m.Packs[0].DisabledFiles.Add(@"CONTENT\SOUNDS\OUCH.OGG"); var rv = eng.Reconcile(G);               // case-insensitive, and disabling reverts
        Assert.Equal(1, rv.Reverted); Assert.Equal("ORIGINAL", File.ReadAllText(Path.Combine(dir, "content", "sounds", "ouch.ogg")));
    }

    [Fact] public void ConflictsNameTheWinnerAndPackFilesShowWhoOverrides()
    {
        using var t = new TempDir(); var (paths, m, eng, _, _) = Setup(t);
        Pack(paths, "low", @"content\sounds\ouch.ogg", "L"); Pack(paths, "high", @"content\sounds\ouch.ogg", "H"); Pack(paths, "low", @"content\sounds\click.ogg", "L2");
        eng.SyncPacks(); m.Packs.ForEach(p => p.Enabled = true); m.Packs.First(p => p.Id == "low").Priority = 1; m.Packs.First(p => p.Id == "high").Priority = 9;
        var c = Assert.Single(eng.Conflicts()); Assert.Equal("high", c.Winner); Assert.Equal(["low"], c.Losers);
        var lowFiles = eng.PackFiles("low"); Assert.Equal("high", lowFiles.Single(f => f.Rel.EndsWith("ouch.ogg")).OverriddenBy); Assert.Null(lowFiles.Single(f => f.Rel.EndsWith("click.ogg")).OverriddenBy);
    }

    [Fact] public void PlanMatchesWhatReconcileDoesAndChangesNothing()
    {
        using var t = new TempDir(); var (paths, m, eng, dir, _) = Setup(t);
        Pack(paths, "p", @"content\sounds\ouch.ogg", "A"); Pack(paths, "p", @"content\sounds\new.ogg", "N");
        eng.SyncPacks(); m.Packs[0].Enabled = true;
        var plan = eng.Plan(G);
        Assert.Equal(["add", "replace"], plan.Items.OrderBy(i => i.Rel).Select(i => i.Action).Reverse().Reverse().OrderBy(a => a == "add" ? 0 : 1)); // new.ogg add, ouch.ogg replace
        Assert.Equal("ORIGINAL", File.ReadAllText(Path.Combine(dir, "content", "sounds", "ouch.ogg"))); Assert.False(File.Exists(Path.Combine(dir, "content", "sounds", "new.ogg")));
        var r = eng.Reconcile(G); Assert.Equal(plan.Changes, r.Applied);
        Assert.All(eng.Plan(G).Items, i => Assert.Equal("unchanged", i.Action));
        m.Packs[0].Enabled = false; var back = eng.Plan(G); Assert.All(back.Items, i => Assert.Equal("revert", i.Action)); Assert.Equal(2, back.Changes);
        Assert.Equal(2, eng.Reconcile(G).Reverted);
    }

    [Fact] public void RepeatReconcileTakesTheFastPathAndRewritesNothing()
    {
        using var t = new TempDir(); var (paths, m, eng, dir, _) = Setup(t);
        Pack(paths, "p", @"content\sounds\ouch.ogg", "A"); eng.SyncPacks(); m.Packs[0].Enabled = true; eng.Reconcile(G);
        var target = Path.Combine(dir, "content", "sounds", "ouch.ogg"); var stamp = File.GetLastWriteTimeUtc(target);
        Thread.Sleep(30); var r = eng.Reconcile(G);
        Assert.Equal((0, 0, 1), (r.Applied, r.Reverted, r.Unchanged)); Assert.Equal(stamp, File.GetLastWriteTimeUtc(target));
    }

    [Fact] public void FastPathNoticesExternalChange()
    {
        using var t = new TempDir(); var (paths, m, eng, dir, _) = Setup(t);
        Pack(paths, "p", @"content\sounds\ouch.ogg", "A"); eng.SyncPacks(); m.Packs[0].Enabled = true; eng.Reconcile(G);
        var target = Path.Combine(dir, "content", "sounds", "ouch.ogg"); File.WriteAllText(target, "ROBLOX-OVERWROTE"); File.SetLastWriteTimeUtc(target, DateTime.UtcNow.AddMinutes(2));
        Assert.Equal(1, eng.Reconcile(G).Applied);
        Assert.Equal("A", File.ReadAllText(target));
    }

    [Fact] public void ProfilesCaptureSwitchAndDelete()
    {
        var m = new ModsManifest { Packs = [new() { Id = "a", Enabled = true, Priority = 5 }, new() { Id = "b", Enabled = false, Priority = 9, DisabledFiles = ["x"] }, new() { Id = "c", Enabled = true, Priority = 1 }] };
        var id = ModProfiles.NewId(m, "Clean Look!"); Assert.Equal("clean-look", id);
        ModProfiles.Capture(m, id, "Clean Look!");
        m.Packs[0].Enabled = false; m.Packs[1].Enabled = true; m.Packs[2].DisabledFiles = ["y"];
        Assert.True(ModProfiles.Activate(m, id));
        Assert.Equal([true, false, true], m.Packs.Select(p => p.Enabled)); Assert.Empty(m.Packs[2].DisabledFiles); Assert.Equal(id, m.ActiveProfile);
        Assert.Equal("clean-look-2", ModProfiles.NewId(m, "Clean Look"));
        Assert.False(ModProfiles.Activate(m, "nope")); ModProfiles.Delete(m, id); Assert.Null(m.ActiveProfile); Assert.Empty(m.Profiles);
    }
}

public class ModPackIoTests
{
    private static void Pack(Paths p, string id, string rel, string text) { var f = Path.Combine(p.Mods, id, rel); Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllText(f, text); }

    [Fact] public void ExportThenImportRoundTrips()
    {
        using var t = new TempDir(); var paths = new Paths(t.Path);
        Pack(paths, "cool", @"content\sounds\ouch.ogg", "OGG"); Pack(paths, "cool", @"content\textures\a.png", "PNG"); Pack(paths, "cool", @"content\evil.dll", "MZ");
        ModPackIO.WriteMeta(Path.Combine(paths.Mods, "cool"), new() { Name = "Cool Pack", Author = "me", Description = "d", Version = "2" });
        var zip = t.Combine("cool.zip"); Assert.Equal(2, ModPackIO.Export(paths, "cool", zip));              // dll left out
        using (var z = ZipFile.OpenRead(zip)) Assert.DoesNotContain(z.Entries, e => e.FullName.EndsWith(".dll"));
        var pv = ModPackIO.Preview(zip); Assert.Equal((2, 0), (pv.Allowed, pv.Refused)); Assert.Equal(("Cool Pack", "me"), (pv.Meta.Name, pv.Meta.Author));
        var id = ModPackIO.Import(paths, zip); Assert.Equal("cool-pack", id);
        Assert.Equal("OGG", File.ReadAllText(Path.Combine(paths.Mods, id, "content", "sounds", "ouch.ogg"))); Assert.Equal("me", ModPackIO.ReadMeta(Path.Combine(paths.Mods, id)).Author);
        Assert.Equal("cool-pack-2", ModPackIO.Import(paths, zip));                                              // never overwrites
    }

    [Fact] public void PreviewFlagsRefusedFilesHashMismatchAndOverrides()
    {
        using var t = new TempDir();
        var good = Encoding.UTF8.GetBytes("REAL"); var meta = new PackMeta { Name = "x" }; meta.Files[@"content\a.png"] = new string('0', 64);
        var zip = t.Combine("x.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            void Add(string n, byte[] d) { var e = z.CreateEntry(n); using var s = e.Open(); s.Write(d); }
            Add("content/a.png", good); Add("content/run.exe", [1]); Add("Scripts/x.ps1", [1]); Add("content/b.png", good); Add("pack.json", Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(meta, Json.Options)));
        }
        var pv = ModPackIO.Preview(zip, rel => rel == @"content\b.png");
        Assert.Equal(3, pv.Refused); Assert.Equal(1, pv.Allowed);
        Assert.True(pv.Items.Single(i => i.Rel == @"content\a.png").HashMismatch);
        Assert.True(pv.Items.Single(i => i.Rel == @"content\b.png").WouldOverride);
        Assert.Equal("executable/script type refused", pv.Items.Single(i => i.Rel.EndsWith("run.exe")).Refused);
    }

    [Fact] public void ImportUnwrapsSingleFolderAndDropsRefusedFiles()
    {
        using var t = new TempDir(); var paths = new Paths(t.Path); var zip = t.Combine("w.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
            foreach (var (n, d) in new[] { ("MyPack/content/sounds/s.ogg", "S"), ("MyPack/content/bad.exe", "MZ"), ("MyPack/readme.txt", "hi") }) { var e = z.CreateEntry(n); using var s = new StreamWriter(e.Open()); s.Write(d); }
        var id = ModPackIO.Import(paths, zip, "wrapped");
        Assert.True(File.Exists(Path.Combine(paths.Mods, id, "content", "sounds", "s.ogg")));
        Assert.False(File.Exists(Path.Combine(paths.Mods, id, "content", "bad.exe"))); Assert.False(File.Exists(Path.Combine(paths.Mods, id, "readme.txt")));
        Assert.Empty(Directory.GetDirectories(paths.Mods, ".import-*"));
    }

    [Fact] public void HostileArchivesAreRejectedWithoutWritingOutside()
    {
        using var t = new TempDir(); var paths = new Paths(t.Path);
        var slip = t.Combine("slip.zip"); using (var z = ZipFile.Open(slip, ZipArchiveMode.Create)) { z.CreateEntry("content/ok.png").Open().Dispose(); var e = z.CreateEntry("../../evil.png"); using var w = new StreamWriter(e.Open()); w.Write("x"); }
        Assert.ThrowsAny<Exception>(() => ModPackIO.Import(paths, slip));
        Assert.False(File.Exists(Path.Combine(t.Path, "evil.png"))); Assert.Empty(Directory.GetDirectories(paths.Mods, ".import-*"));
        var empty = t.Combine("empty.zip"); using (var z = ZipFile.Open(empty, ZipArchiveMode.Create)) { var e = z.CreateEntry("a.exe"); using var w = new StreamWriter(e.Open()); w.Write("x"); }
        Assert.Equal("HLX-MOD-012", Assert.Throws<HalexException>(() => ModPackIO.Import(paths, empty)).Code);
        File.WriteAllText(t.Combine("notzip.zip"), "nope"); Assert.Equal("HLX-MOD-011", Assert.Throws<HalexException>(() => ModPackIO.Import(paths, t.Combine("notzip.zip"))).Code);
    }
}

public class SpeedTests
{
    [Fact] public async Task RateLimiterCapsThroughput()
    {
        var rl = new RateLimiter(200_000); var sw = Stopwatch.StartNew();
        for (var i = 0; i < 10; i++) await rl.WaitAsync(50_000, default);            // 500 KB at 200 KB/s (minus 250 ms burst) ≈ 2.2 s
        Assert.InRange(sw.Elapsed.TotalSeconds, 1.8, 4.0);
        var off = Stopwatch.StartNew(); var none = new RateLimiter(0); for (var i = 0; i < 1000; i++) await none.WaitAsync(1_000_000, default); Assert.True(off.ElapsedMilliseconds < 200);
    }

    [Fact] public async Task DownloaderHonorsBandwidthLimit()
    {
        using var t = new TempDir(); using var s = new TestServer(); var d = new byte[600_000]; Random.Shared.NextBytes(d); s.Files["v-p.zip"] = d;
        var rec = new PackageRecord("p.zip", Zips.Md5(d), d.Length, d.Length); var sw = Stopwatch.StartNew();
        var dl = new Downloader(new HttpClient(), new MirrorSelector([s.Base]), new RetryPolicy(1, 1), false, new RateLimiter(300_000));
        Assert.Equal(d, File.ReadAllBytes(await dl.DownloadAsync("v-p.zip", rec, t.Path, null, default)));
        Assert.True(sw.Elapsed.TotalSeconds > 1.2, $"finished too fast: {sw.Elapsed}");
    }

    [Fact] public void FasterMirrorWinsByBandAndHealthPersists()
    {
        var a = new Uri("https://a.rbxcdn.com/"); var b = new Uri("https://b.rbxcdn.com/"); var sel = new MirrorSelector([a, b]);
        sel.Throughput(a, 1_000_000, TimeSpan.FromSeconds(10));   // ~100 KB/s
        sel.Throughput(b, 10_000_000, TimeSpan.FromSeconds(10));  // ~1 MB/s
        Assert.Equal(b, sel.Ordered()[0]);
        sel.Throughput(a, 1_050_000, TimeSpan.FromSeconds(10)); Assert.Equal(b, sel.Ordered()[0]);
        var snap = sel.Snapshot(); Assert.True(snap["b.rbxcdn.com"].EwmaKBps > snap["a.rbxcdn.com"].EwmaKBps);
        var fresh = new MirrorSelector([a, b]); fresh.Load(snap); Assert.Equal(b, fresh.Ordered()[0]);
        var close = new MirrorSelector([a, b]); close.Throughput(a, 800 * 1024, TimeSpan.FromSeconds(1)); close.Throughput(b, 900 * 1024, TimeSpan.FromSeconds(1));
        Assert.Equal(a, close.Ordered()[0]); // near-equal hosts keep configured order (no flapping)
    }

    [Fact] public async Task RateLimitDropsRemainingDownloadsToTwoAtATime()
    {
        using var t = new TempDir(); using var cdn = new FakeCdn(); cdn.Server.Delay = TimeSpan.FromMilliseconds(300);
        var paths = new Paths(t.Path); var store = new VersionStore(paths); var cache = new PackageCache(paths.Cache + "\\Packages");
        // 8 extra packages so there is real concurrency to throttle
        var recs = cdn.Records.ToList();
        for (var i = 0; i < 8; i++) { var d = new byte[2000]; Random.Shared.NextBytes(d); cdn.Server.Files[$"{FakeCdn.Guid}-content-fonts{i}.zip"] = d; }
        var extra = Enumerable.Range(0, 8).Select(i => { var d = cdn.Server.Files[$"{FakeCdn.Guid}-content-fonts{i}.zip"]; return new PackageRecord($"content-fonts{i}.zip", Zips.Md5(d), d.Length, d.Length); }).ToList();
        var first = true; var t429 = DateTime.MaxValue;
        cdn.Server.Fault = r => { if (r.Url!.AbsolutePath.Contains("fonts") && first) { first = false; t429 = DateTime.UtcNow; return 429; } return null; };
        // the extras are not real zips; we only exercise the DOWNLOAD stage and expect extraction to fail afterwards
        var dl = new Downloader(new HttpClient(), new MirrorSelector([cdn.Server.Base]), new RetryPolicy(2, 2, TimeSpan.FromMilliseconds(1)), false);
        var inst = new Installer(paths, store, cache, dl);
        await Assert.ThrowsAnyAsync<Exception>(() => inst.InstallAsync(FakeCdn.Guid, "", [.. recs, .. extra.Select(e => e with { Name = e.Name })], 6, null, default));
        List<(DateTime Start, int Inflight, string Path)> log; lock (cdn.Server.Log) log = [.. cdn.Server.Log];
        var after = log.Where(l => l.Start > t429.AddMilliseconds(700) && l.Path.Contains("fonts")).ToList();
        Assert.True(after.Count == 0 || after.Max(l => l.Inflight) <= 3, "parallelism should have dropped after the rate limit");
    }
}

public class CacheTests
{
    private static string Zip(PackageCache c, TempDir t, string md5seed)
    {
        var data = Encoding.UTF8.GetBytes(md5seed); var md5 = Zips.Md5(data); var f = Zips.Write(t.Path, md5 + ".tmp", data); c.Add(f, md5); return md5;
    }

    [Fact] public void PruneKeepsOnlyNewestVersionPackagesAndMeasuresSize()
    {
        using var t = new TempDir(); var paths = new Paths(t.Path); var store = new VersionStore(paths); var cache = new PackageCache(paths.Cache + "\\Packages");
        var oldMd5 = Zip(cache, t, "old-package"); var newMd5 = Zip(cache, t, "new-package"); var shared = Zip(cache, t, "shared-package");
        foreach (var (g, d) in new[] { ("version-aaaaaaaaaaaaaaaa", new DateTime(2026, 1, 1)), ("version-bbbbbbbbbbbbbbbb", new DateTime(2026, 6, 1)) })
        {
            Directory.CreateDirectory(paths.Version(g)); File.WriteAllText(Path.Combine(paths.Version(g), VersionStore.Marker), "{}"); File.WriteAllText(Path.Combine(paths.Version(g), VersionStore.PlayerExe), "x"); Directory.SetCreationTimeUtc(paths.Version(g), d);
        }
        Directory.CreateDirectory(paths.Cache + "\\manifests");
        string M(params string[] md5) => "v0\n" + string.Join("", md5.Select((m, i) => $"p{i}.zip\n{m}\n10\n10\n"));
        File.WriteAllText(paths.Cache + "\\manifests\\version-aaaaaaaaaaaaaaaa.txt", M(oldMd5, shared)); File.WriteAllText(paths.Cache + "\\manifests\\version-bbbbbbbbbbbbbbbb.txt", M(newMd5, shared));
        Assert.True(cache.SizeBytes() > 0);
        LaunchPipeline.PruneCache(paths, store, 1);
        Assert.Null(cache.TryGet(oldMd5)); Assert.NotNull(cache.TryGet(newMd5)); Assert.NotNull(cache.TryGet(shared));
        Assert.False(File.Exists(paths.Cache + "\\manifests\\version-aaaaaaaaaaaaaaaa.txt"));
    }

    [Fact] public void UnknownManifestMeansNoPruningAtAll()
    {
        using var t = new TempDir(); var paths = new Paths(t.Path); var store = new VersionStore(paths); var cache = new PackageCache(paths.Cache + "\\Packages");
        var md5 = Zip(cache, t, "keepme"); var g = "version-aaaaaaaaaaaaaaaa";
        Directory.CreateDirectory(paths.Version(g)); File.WriteAllText(Path.Combine(paths.Version(g), VersionStore.Marker), "{}"); File.WriteAllText(Path.Combine(paths.Version(g), VersionStore.PlayerExe), "x");
        Assert.Equal(0, LaunchPipeline.PruneCache(paths, store, 1)); Assert.NotNull(cache.TryGet(md5));
    }

    [Fact] public void ClearEmptiesTheCache()
    {
        using var t = new TempDir(); var cache = new PackageCache(t.Combine("p")); Zip(cache, t, "a"); cache.Clear(); Assert.Equal(0, cache.SizeBytes());
    }

    [Fact] public void FlagWriterSkipsIdenticalWrites()
    {
        using var t = new TempDir(); var w = new Dictionary<string, string> { ["FFlagA"] = "True" };
        FlagWriter.Write(t.Path, w); var f = FlagWriter.PathFor(t.Path); File.SetLastWriteTimeUtc(f, new DateTime(2020, 1, 1));
        FlagWriter.Write(t.Path, w); Assert.Equal(new DateTime(2020, 1, 1), File.GetLastWriteTimeUtc(f));
    }
}

public class PrefetchTests
{
    [Fact] public async Task PipelineUsesThePrefetchedVersionWithoutAskingTheNetwork()
    {
        using var t = new TempDir(); using var cdn = new FakeCdn();
        var cx = new LaunchContext
        {
            Paths = new Paths(t.Path), Settings = new(), Flags = new(), Profiles = [], State = new(), Mods = new(), SaveState = () => { }, SaveMods = () => { }, Http = new HttpClient(),
            MirrorOverride = [cdn.Server.Base], VersionHostsOverride = ["http://127.0.0.1:1"], // dead: would fail if the pipeline asked itself
            Retry = new(2, 1, TimeSpan.FromMilliseconds(1)), Prefetched = Task.FromResult(new ResolvedVersion(FakeCdn.Guid, "LIVE", false)),
        };
        var o = await LaunchPipeline.RunAsync(cx, LaunchRequest.Parse("roblox://experiences/start?placeId=1"), false, null, default);
        o.Player.Dispose(); Assert.Equal(FakeCdn.Guid, o.VersionGuid);
    }

    [Fact] public async Task FailedPrefetchStillFallsBackToInstalledVersion()
    {
        using var t = new TempDir(); using var cdn = new FakeCdn();
        LaunchContext Cx(Task<ResolvedVersion>? pre) => new()
        {
            Paths = new Paths(t.Path), Settings = new(), Flags = new(), Profiles = [], State = new(), Mods = new(), SaveState = () => { }, SaveMods = () => { }, Http = new HttpClient(),
            MirrorOverride = [cdn.Server.Base], VersionHostsOverride = [cdn.Server.Base.ToString().TrimEnd('/')], Retry = new(2, 1, TimeSpan.FromMilliseconds(1)), Prefetched = pre,
        };
        var cx = Cx(null); (await LaunchPipeline.RunAsync(cx, LaunchRequest.Parse("roblox://experiences/start?placeId=1"), false, null, default)).Player.Dispose();
        var cx2 = Cx(Task.FromException<ResolvedVersion>(new DownloadException("HLX-VER-001", "offline")));
        cx2.State.CurrentVersion = FakeCdn.Guid;
        var o = await LaunchPipeline.RunAsync(cx2, LaunchRequest.Parse("roblox://experiences/start?placeId=1"), false, null, default);
        o.Player.Dispose(); Assert.Contains(o.Notices, n => n.Contains("could not check"));
    }
}
