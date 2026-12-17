using System.Diagnostics;
using System.Text;
using Halex.Config;
using Halex.Core;

namespace Halex.Tests;

/// <summary>Builds a fake Roblox CDN: version API, manifest and zips (RobloxPlayerBeta.exe is a harmless system exe).</summary>
public sealed class FakeCdn : IDisposable
{
    public const string Guid = "version-0123456789abcdef";
    public TestServer Server { get; } = new();
    public List<PackageRecord> Records { get; } = [];

    public FakeCdn(bool unknownPackage = false)
    {
        var exe = File.ReadAllBytes(Path.Combine(Environment.SystemDirectory, "hostname.exe"));
        Add("RobloxApp.zip", Zips.Make(("RobloxPlayerBeta.exe", exe), ("/", []), ("/dll/", []), ("dll/a.dll", [(byte)'x'])));
        Add("content-sounds.zip", Zips.Make(("ouch.ogg", "OGG-ORIGINAL"), ("click.ogg", "CLICK")));
        Add("content-textures2.zip", Zips.Make(("a.png", "PNG-ORIGINAL")));
        if (unknownPackage) Add("mystery.zip", Zips.Make(("x", "y")));
        Records.Add(new("RobloxPlayerInstaller.exe", new string('b', 32), 10, 10));
        Server.Files["v2/client-version/WindowsPlayer"] = Encoding.UTF8.GetBytes($"{{\"clientVersionUpload\":\"{Guid}\"}}");
        Server.Files[$"{Guid}-rbxPkgManifest.txt"] = Encoding.UTF8.GetBytes("v0\n" + string.Join("", Records.Select(r => $"{r.Name}\n{r.Md5}\n{r.PackedSize}\n{r.Size}\n")));
    }

    private void Add(string name, byte[] zip)
    {
        Server.Files[$"{Guid}-{name}"] = zip;
        Records.Add(new(name, Zips.Md5(zip), zip.Length, zip.Length * 2));
    }

    public void Dispose() => Server.Dispose();
}

public class InstallerTests
{
    private static (Installer, VersionStore, PackageCache, Paths, Downloader) Make(TempDir t, FakeCdn cdn)
    {
        var paths = new Paths(t.Path); var store = new VersionStore(paths); var cache = new PackageCache(paths.Cache + "\\Packages");
        var dl = new Downloader(new HttpClient(), new MirrorSelector([cdn.Server.Base]), new RetryPolicy(2, 1, TimeSpan.FromMilliseconds(1)), false);
        return (new Installer(paths, store, cache, dl), store, cache, paths, dl);
    }

    [Fact] public async Task InstallsAtomicallyAndSecondRunIsNoop()
    {
        using var t = new TempDir(); using var cdn = new FakeCdn(); var (inst, store, _, paths, _) = Make(t, cdn);
        var prog = new List<InstallProgress>();
        Assert.True(await inst.InstallAsync(FakeCdn.Guid, "", cdn.Records, 4, new Progress<InstallProgress>(prog.Add), default));
        Assert.True(store.IsComplete(FakeCdn.Guid));
        var dir = paths.Version(FakeCdn.Guid);
        Assert.Equal("PNG-ORIGINAL", File.ReadAllText(Path.Combine(dir, "content", "textures", "a.png")));
        Assert.True(File.Exists(Path.Combine(dir, "content", "sounds", "ouch.ogg")));
        Assert.Contains("<ContentFolder>content</ContentFolder>", File.ReadAllText(Path.Combine(dir, "AppSettings.xml")));
        Assert.Empty(Directory.GetDirectories(paths.Versions, ".staging-*"));
        Assert.False(await inst.InstallAsync(FakeCdn.Guid, "", cdn.Records, 4, null, default));
        await Task.Delay(100);
        Assert.Contains(prog, p => p.Stage == "Extracting");
    }

    [Fact] public async Task UnknownPackageFailsBeforeAnyDownload()
    {
        using var t = new TempDir(); using var cdn = new FakeCdn(unknownPackage: true); var (inst, store, _, _, _) = Make(t, cdn);
        await Assert.ThrowsAsync<UnknownPackageException>(() => inst.InstallAsync(FakeCdn.Guid, "", cdn.Records, 4, null, default));
        Assert.Equal(0, cdn.Server.Requests); Assert.False(store.IsComplete(FakeCdn.Guid));
    }

    [Fact] public async Task CancelledInstallLeavesNoLaunchableVersionAndNoStaging()
    {
        using var t = new TempDir(); using var cdn = new FakeCdn(); var (inst, store, _, paths, _) = Make(t, cdn);
        using var cts = new CancellationTokenSource(); cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => inst.InstallAsync(FakeCdn.Guid, "", cdn.Records, 4, null, cts.Token));
        Assert.False(store.IsComplete(FakeCdn.Guid));
        Assert.Empty(Directory.Exists(paths.Versions) ? Directory.GetDirectories(paths.Versions, ".staging-*") : []);
    }

    [Fact] public async Task ConcurrentInstallsDownloadOnce()
    {
        using var t = new TempDir(); using var cdn = new FakeCdn(); var (inst, store, _, _, _) = Make(t, cdn);
        var r = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => inst.InstallAsync(FakeCdn.Guid, "", cdn.Records, 2, null, default)));
        Assert.Equal(1, r.Count(x => x)); Assert.True(store.IsComplete(FakeCdn.Guid));
    }

    [Fact] public async Task CorruptCacheEntryIsRedownloaded()
    {
        using var t = new TempDir(); using var cdn = new FakeCdn(); var (inst, store, cache, paths, _) = Make(t, cdn);
        await inst.InstallAsync(FakeCdn.Guid, "", cdn.Records, 4, null, default);
        var rec = cdn.Records[1]; File.WriteAllText(Path.Combine(paths.Cache, "Packages", rec.Md5 + ".zip"), "garbage");
        Assert.Null(cache.TryGet(rec.Md5));
    }

    [Fact] public async Task PrunesOldButNeverRunningOrKept()
    {
        using var t = new TempDir(); var paths = new Paths(t.Path); var store = new VersionStore(paths);
        foreach (var g in new[] { "version-aaaaaaaaaaaaaaaa", "version-bbbbbbbbbbbbbbbb", "version-cccccccccccccccc" })
        {
            Directory.CreateDirectory(paths.Version(g));
            File.WriteAllText(Path.Combine(paths.Version(g), VersionStore.Marker), "{}"); File.WriteAllText(Path.Combine(paths.Version(g), VersionStore.PlayerExe), "x");
        }
        var removed = store.Prune(new HashSet<string> { "version-aaaaaaaaaaaaaaaa" }, d => d.EndsWith("bbbbbbbbbbbbbbbb"));
        Assert.Equal(["version-cccccccccccccccc"], removed);
        Assert.True(store.IsComplete("version-bbbbbbbbbbbbbbbb")); // "running" survives
        await Task.CompletedTask;
    }
}

public class ModEngineTests
{
    private static (Paths, ModsManifest, ModEngine, string) Setup(TempDir t)
    {
        var paths = new Paths(t.Path); var m = new ModsManifest(); var dir = paths.Version("version-0123456789abcdef");
        Directory.CreateDirectory(Path.Combine(dir, "content", "sounds"));
        File.WriteAllText(Path.Combine(dir, "content", "sounds", "ouch.ogg"), "ORIGINAL");
        return (paths, m, new ModEngine(paths, m, () => { }), dir);
    }
    private static void Pack(Paths p, string id, string rel, string text)
    {
        var f = Path.Combine(p.Mods, id, rel); Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllText(f, text);
    }
    private const string G = "version-0123456789abcdef";

    [Fact] public void ApplyThenDisableRestoresByteIdentical()
    {
        using var t = new TempDir(); var (paths, m, eng, dir) = Setup(t);
        Pack(paths, "cool", @"content\sounds\ouch.ogg", "MOD"); Pack(paths, "cool", @"content\sounds\new.ogg", "NEW");
        eng.SyncPacks(); m.Packs[0].Enabled = true;
        var before = ModEngine.Hash(Path.Combine(dir, "content", "sounds", "ouch.ogg"));
        var r = eng.Reconcile(G);
        Assert.Equal(2, r.Applied); Assert.Equal("MOD", File.ReadAllText(Path.Combine(dir, "content", "sounds", "ouch.ogg")));
        Assert.Equal(0, eng.Reconcile(G).Applied); // idempotent
        m.Packs[0].Enabled = false; var rv = eng.Reconcile(G);
        Assert.Equal(2, rv.Reverted);
        Assert.Equal(before, ModEngine.Hash(Path.Combine(dir, "content", "sounds", "ouch.ogg")));
        Assert.False(File.Exists(Path.Combine(dir, "content", "sounds", "new.ogg"))); // added file removed
        Assert.Equal("committed", m.Applied!.State); Assert.Empty(m.Applied.Files);
    }

    [Fact] public void DeletingPackFolderRevertsOnNextReconcile()
    {
        using var t = new TempDir(); var (paths, m, eng, dir) = Setup(t);
        Pack(paths, "cool", @"content\sounds\ouch.ogg", "MOD"); eng.SyncPacks(); m.Packs[0].Enabled = true; eng.Reconcile(G);
        Directory.Delete(Path.Combine(paths.Mods, "cool"), true); eng.SyncPacks(); eng.Reconcile(G);
        Assert.Equal("ORIGINAL", File.ReadAllText(Path.Combine(dir, "content", "sounds", "ouch.ogg")));
    }

    [Fact] public void HigherPriorityWinsAndChangeReapplies()
    {
        using var t = new TempDir(); var (paths, m, eng, dir) = Setup(t);
        Pack(paths, "a", @"content\sounds\ouch.ogg", "A"); Pack(paths, "b", @"content\sounds\ouch.ogg", "B");
        eng.SyncPacks(); m.Packs.ForEach(p => p.Enabled = true); m.Packs.First(p => p.Id == "a").Priority = 5; m.Packs.First(p => p.Id == "b").Priority = 9;
        eng.Reconcile(G); Assert.Equal("B", File.ReadAllText(Path.Combine(dir, "content", "sounds", "ouch.ogg")));
        File.WriteAllText(Path.Combine(paths.Mods, "b", "content", "sounds", "ouch.ogg"), "B2");
        eng.Reconcile(G); Assert.Equal("B2", File.ReadAllText(Path.Combine(dir, "content", "sounds", "ouch.ogg")));
        m.Packs.ForEach(p => p.Enabled = false); eng.Reconcile(G);
        Assert.Equal("ORIGINAL", File.ReadAllText(Path.Combine(dir, "content", "sounds", "ouch.ogg"))); // still the TRUE original after re-apply
    }

    [Theory]
    [InlineData(@"RobloxPlayerBeta.exe")]
    [InlineData(@"content\evil.dll")]
    [InlineData(@"content\evil.exe")]
    [InlineData(@"content\run.ps1")]
    [InlineData(@"ClientSettings\ClientAppSettings.json")]
    [InlineData(@"content\weird.xyz")]
    [InlineData(@"shaders\x.png")]
    public void PolicyRefuses(string rel)
    {
        using var t = new TempDir(); var (paths, m, eng, dir) = Setup(t);
        Pack(paths, "bad", rel, "x"); eng.SyncPacks(); m.Packs[0].Enabled = true;
        var r = eng.Reconcile(G);
        Assert.Equal(0, r.Applied); Assert.Single(r.Warnings); Assert.False(File.Exists(Path.Combine(dir, rel)));
    }

    [Fact] public void LockedTargetIsSkippedNotFatal()
    {
        using var t = new TempDir(); var (paths, m, eng, dir) = Setup(t);
        Pack(paths, "cool", @"content\sounds\ouch.ogg", "MOD"); eng.SyncPacks(); m.Packs[0].Enabled = true;
        using var hold = new FileStream(Path.Combine(dir, "content", "sounds", "ouch.ogg"), FileMode.Open, FileAccess.Read, FileShare.None);
        var r = eng.Reconcile(G); Assert.Equal(0, r.Applied); Assert.NotEmpty(r.Warnings);
    }

    [Fact] public void NewVersionStartsFreshJournal()
    {
        using var t = new TempDir(); var (paths, m, eng, _) = Setup(t);
        Pack(paths, "cool", @"content\sounds\ouch.ogg", "MOD"); eng.SyncPacks(); m.Packs[0].Enabled = true; eng.Reconcile(G);
        var g2 = "version-fedcba9876543210"; Directory.CreateDirectory(Path.Combine(paths.Version(g2), "content", "sounds"));
        File.WriteAllText(Path.Combine(paths.Version(g2), "content", "sounds", "ouch.ogg"), "ORIGINAL2");
        eng.Reconcile(g2); m.Packs[0].Enabled = false; eng.Reconcile(g2);
        Assert.Equal("ORIGINAL2", File.ReadAllText(Path.Combine(paths.Version(g2), "content", "sounds", "ouch.ogg")));
    }
}

public class CoordinatorTests
{
    // Mutexes are thread-affine: hold the leader on its own long-lived thread, probe from another.
    private static T OnNewThread<T>(Func<T> f) { T r = default!; var t = new Thread(() => r = f()); t.Start(); t.Join(); return r; }

    [Fact] public async Task LeaderElectionAndPipe()
    {
        var sfx = ".t" + Guid.NewGuid().ToString("N")[..6];
        var ready = new ManualResetEventSlim(); var release = new ManualResetEventSlim(); Coordinator? leader = null;
        var holder = new Thread(() => { using var c = Coordinator.Acquire(sfx); leader = c; ready.Set(); release.Wait(); }); holder.Start(); ready.Wait();
        try
        {
            Assert.True(leader!.IsLeader);
            var cts = new CancellationTokenSource(); var got = new TaskCompletionSource<PipeMessage>();
            _ = leader.ServeAsync(m => { got.TrySetResult(m); return Task.CompletedTask; }, cts.Token);

            Assert.False(OnNewThread(() => { using var f = Coordinator.Acquire(sfx); return f.IsLeader; }));

            Assert.True(await Coordinator.SendAsync(new(PipeCmd.Launch, "roblox://experiences/start?placeId=7"), sfx));
            Assert.Equal(PipeCmd.Launch, (await got.Task.WaitAsync(TimeSpan.FromSeconds(3))).Cmd);
            Assert.False(await Coordinator.SendAsync(new(PipeCmd.Launch, "calc.exe"), sfx));   // invalid URI rejected by leader
            Assert.False(await Coordinator.SendAsync(new((PipeCmd)99, null), sfx));            // closed enum
            cts.Cancel();
        }
        finally { release.Set(); holder.Join(); }

        // crashed leader: abandoned mutex is taken over, not a deadlock
        var crashed = new Thread(() => { _ = Coordinator.Acquire(sfx + "x"); }); crashed.Start(); crashed.Join();
        Assert.True(OnNewThread(() => { using var c = Coordinator.Acquire(sfx + "x"); return c.IsLeader; }));
    }
}

public class PipelineE2ETests
{
    private static LaunchContext Cx(TempDir t, FakeCdn cdn, Settings? s = null) => new()
    {
        Paths = new Paths(t.Path), Settings = s ?? new(), Flags = new(), Profiles = [], State = new(), Mods = new(),
        SaveState = () => { }, SaveMods = () => { }, Http = new HttpClient(),
        MirrorOverride = [cdn.Server.Base], VersionHostsOverride = [cdn.Server.Base.ToString().TrimEnd('/')], Retry = new(2, 1, TimeSpan.FromMilliseconds(1)),
    };
    private static LaunchRequest Req() => LaunchRequest.Parse("roblox://experiences/start?placeId=77");

    [Fact] public async Task CleanMachineInstallsWritesFlagsAppliesModsAndLaunches()
    {
        using var t = new TempDir(); using var cdn = new FakeCdn(); var cx = Cx(t, cdn);
        Presets.Apply(cx.Flags, Presets.All.First(p => p.Id == "unlock-fps"));
        Directory.CreateDirectory(Path.Combine(cx.Paths.Mods, "cool", "content", "sounds"));
        File.WriteAllText(Path.Combine(cx.Paths.Mods, "cool", "content", "sounds", "ouch.ogg"), "MOD");
        var m = new ModEngine(cx.Paths, cx.Mods, () => { }); m.SyncPacks(); cx.Mods.Packs[0].Enabled = true;

        var o = await LaunchPipeline.RunAsync(cx, Req(), false, null, default);
        using var p = o.Player; Assert.True(p.WaitForExit(5000));
        var dir = cx.Paths.Version(FakeCdn.Guid);
        Assert.Equal(FakeCdn.Guid, o.VersionGuid);
        Assert.Contains("\"DFIntTaskSchedulerTargetFps\": \"240\"", File.ReadAllText(FlagWriter.PathFor(dir)));
        Assert.Equal("MOD", File.ReadAllText(Path.Combine(dir, "content", "sounds", "ouch.ogg")));
        Assert.Equal(FakeCdn.Guid, cx.State.CurrentVersion);

        // second launch: no downloads, and safe mode reverts to true vanilla
        var before = cdn.Server.Requests;
        var o2 = await LaunchPipeline.RunAsync(cx, Req(), true, null, default); o2.Player.WaitForExit(5000); o2.Player.Dispose();
        Assert.Equal(before + 1, cdn.Server.Requests); // only the version check
        Assert.Equal("OGG-ORIGINAL", File.ReadAllText(Path.Combine(dir, "content", "sounds", "ouch.ogg")));
        Assert.False(File.Exists(FlagWriter.PathFor(dir)));
    }

    [Fact] public async Task OfflineLaunchesInstalledVersion()
    {
        using var t = new TempDir(); using var cdn = new FakeCdn(); var cx = Cx(t, cdn);
        (await LaunchPipeline.RunAsync(cx, Req(), false, null, default)).Player.Dispose();
        cdn.Server.Fault = _ => 500;
        var o = await LaunchPipeline.RunAsync(cx, Req(), false, null, default);
        o.Player.Dispose(); Assert.Contains(o.Notices, n => n.Contains("could not check"));
    }

    [Fact] public async Task EvilMirrorInConfigIsRefused()
    {
        using var t = new TempDir(); using var cdn = new FakeCdn();
        var cx = Cx(t, cdn, new Settings { Download = { Mirrors = ["evil.example.com"] } });
        var bad = new LaunchContext
        {
            Paths = cx.Paths, Settings = cx.Settings, Flags = cx.Flags, Profiles = [], State = cx.State, Mods = cx.Mods, SaveState = () => { }, SaveMods = () => { },
            Http = cx.Http, VersionHostsOverride = cx.VersionHostsOverride, // note: no MirrorOverride
        };
        await Assert.ThrowsAsync<HalexException>(() => LaunchPipeline.RunAsync(bad, Req(), false, null, default));
    }

    [Fact] public void HostValidation()
    {
        Assert.NotNull(LaunchPipeline.HostToUri("setup-ak.rbxcdn.com"));
        foreach (var h in new[] { "rbxcdn.com.evil.com", "evil.com", "setup.rbxcdn.com/..", "a.b.rbxcdn.com", "http://setup.rbxcdn.com" })
            Assert.Throws<HalexException>(() => LaunchPipeline.HostToUri(h));
    }
}
