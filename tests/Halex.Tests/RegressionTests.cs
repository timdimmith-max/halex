using System.Text;
using System.Text.Json.Nodes;
using Halex.Config;
using Halex.Core;
using Halex.Integrations;
using Microsoft.Win32;

namespace Halex.Tests;

/// <summary>Bugs found in the 0.1.2 review. Each test failed before its fix.</summary>
public class LinkRegressionTests
{
    private const string App = "roblox-player:1+launchmode:app+launchtime:1700000000000";

    [Theory] [InlineData("ar_001")] [InlineData("zh_hans")] [InlineData("en_us")] [InlineData("fil_ph")] [InlineData("pt-BR")]
    public void EveryRobloxLocaleIsKept(string l) => Assert.Contains($"robloxLocale:{l}", LaunchRequest.Parse($"{App}+robloxLocale:{l}+gameLocale:{l}").ToArgument(1));

    [Fact] public void NewFieldsNeverBlockALaunch()
    {
        var strict = LaunchRequest.Parse(App + "+newField:abc");
        Assert.Equal(["newField"], strict.Dropped); Assert.DoesNotContain("newField", strict.ToArgument(1));
        Assert.Contains("newField:abc", LaunchRequest.Parse(App + "+newField:abc", strict: false).ToArgument(1));
        Assert.DoesNotContain("evil", LaunchRequest.Parse(App + "+newField:\" -j http://evil", strict: false).ToArgument(1)); // harmful characters are dropped in both modes
        Assert.Equal(["LaunchExp"], LaunchRequest.Parse(App + "+LaunchExp:a b c").Dropped);                                   // cosmetic field, odd value
    }

    [Fact] public void DocumentedDeepLinksWork()
    {
        var json = LaunchRequest.Parse("roblox://experiences/start?placeId=1818&launchData=%7B%22room%22%3A1%7D");
        Assert.Equal(1818, json.PlaceId); Assert.EndsWith("launchData=%7B%22room%22%3A1%7D", json.ToArgument(1));
        Assert.Equal("roblox://placeId=1818&launchData=hi", LaunchRequest.Parse("roblox://placeId=1818&launchData=hi").ToArgument(1));
        Assert.Equal(1818, LaunchRequest.Parse("roblox://placeId=1818/").PlaceId);
        Assert.Equal(["joinAttemptId"], LaunchRequest.Parse("roblox://experiences/start?placeId=1&joinAttemptId=9").Dropped);
        Assert.True(LaunchRequest.Parse("roblox://placeId=1&linkCode=123").IsPrivate);
    }

    [Theory]
    [InlineData("roblox://placeId=1 -j http://evil")] [InlineData("roblox://placeId=1&code=a b")] [InlineData("roblox://placeId=1&launchData=%0a--evil")] [InlineData("roblox://evil/start?placeId=1")]
    public void HostileDeepLinksAreStillRefused(string raw) => Assert.Throws<UriException>(() => LaunchRequest.Parse(raw));

    [Fact] public void LaunchDataCanNeverCarryRawQuotesOrSpaces() =>
        Assert.Matches(@"^[A-Za-z0-9:/?=&.%_~-]+$", LaunchRequest.Parse("roblox://experiences/start?placeId=1&launchData=%22%20--flag%20%22").ToArgument(1));
}

[Collection("sandbox")] // these share HKCU\Software\HalexSandbox
public class HandlerRegressionTests : IDisposable
{
    private const string Cmd = @"Software\HalexSandbox\Classes\roblox-player\shell\open\command";
    private readonly TempDir _t = new();
    public void Dispose() { Registry.CurrentUser.DeleteSubKeyTree(@"Software\HalexSandbox", false); _t.Dispose(); }

    private AppHost Start() => AppHost.Create(new Paths(_t.Path));
    private static void Take(string who) { using var k = Registry.CurrentUser.CreateSubKey(Cmd); k.SetValue(null, who); }
    private static string? Owner() { using var k = Registry.CurrentUser.OpenSubKey(Cmd); return k?.GetValue(null) as string; }
    private AppHost Registered() { Take("other.exe"); var h = Start(); h.RegisterAll(); Assert.Contains("Halex.exe", Owner()); return h; }

    [Fact] public void RestoreStaysRestoredAfterARestart()
    {
        Registered().RestoreHandlers(); Assert.Equal("other.exe", Owner());
        Assert.Equal(0, Start().RepairHandlers()); Assert.Equal("other.exe", Owner());
    }

    [Fact] public void TurningAutoRepairOffIsRespected()
    {
        var h = Registered(); h.Settings.Registry.AutoRepair = false; h.SaveSettings(); Take("other.exe");
        Assert.Equal(0, Start().RepairHandlers()); Assert.Equal("other.exe", Owner());
    }

    [Fact] public void StopsFightingAnotherLauncherAfterThreeRepairs()
    {
        Registered();
        for (var i = 0; i < 3; i++) { Take("rival.exe"); Assert.Equal(1, Start().RepairHandlers()); }
        Take("rival.exe"); Assert.Equal(0, Start().RepairHandlers());
        Assert.Equal("rival.exe", Owner()); Assert.Equal("rival.exe", Start().State.Registry.ContestedBy);
        var h = Start(); h.RegisterAll(); Assert.Null(h.State.Registry.ContestedBy); Assert.Contains("Halex.exe", Owner());   // the user decided: start fresh
    }

    [Fact] public void SwitchingALinkTypeOffHandsItBackAtOnce()
    {
        var h = Registered(); h.Settings.Registry.HandleRobloxPlayer = false; h.ApplySchemeSettings();
        Assert.Equal("other.exe", Owner()); Assert.Equal(HandlerState.Registered, h.Registry.Status("roblox").State);
    }

    [Fact] public void OldRepairsAreForgotten()
    {
        var h = Registered(); h.State.Registry.RecentRepairs = [.. Enumerable.Repeat(DateTime.UtcNow.AddDays(-8).ToString("o"), 5)]; h.SaveState();
        Take("rival.exe"); Assert.Equal(1, Start().RepairHandlers());
    }
}

public class ConfigRegressionTests
{
    private static ConfigStore<Settings> Store(TempDir t) => new(t.Combine("settings.json"), 1, t.Combine("bk"));

    [Theory] [InlineData("{\"schemaVersion\":\"1\"}")] [InlineData("{\"schemaVersion\":-4}")] [InlineData("{\"schemaVersion\":1,\"launch\":5}")] [InlineData("")]
    public void NothingInTheFileCanCrashStartup(string text)
    {
        using var t = new TempDir(); File.WriteAllText(t.Combine("settings.json"), text);
        var s = Store(t); Assert.Equal("LIVE", s.Load().Launch.Channel); Assert.NotEmpty(s.Notices);
    }

    [Fact] public void NullSectionsMeanDefaultsAndKeepTheRest()
    {
        using var t = new TempDir(); File.WriteAllText(t.Combine("settings.json"), "{\"schemaVersion\":1,\"launch\":null,\"download\":{\"mirrors\":[null,\"setup.rbxcdn.com\"],\"maxParallel\":7}}");
        var s = Store(t).Load(); Assert.Equal("LIVE", s.Launch.Channel); Assert.Equal(7, s.Download.MaxParallel); Assert.Equal(["setup.rbxcdn.com"], s.Download.Mirrors);
    }

    [Fact] public void ABrieflyLockedFileIsWaitedFor()
    {
        using var t = new TempDir(); var f = t.Combine("settings.json"); File.WriteAllText(f, "{\"download\":{\"maxParallel\":7}}");
        var hold = File.Open(f, FileMode.Open, FileAccess.Read, FileShare.None); var free = new Thread(() => { Thread.Sleep(250); hold.Dispose(); }); free.Start(); // own thread: a busy CI pool may not run a task in time
        Assert.Equal(7, Store(t).Load().Download.MaxParallel); free.Join();
    }

    [Fact] public void CorruptFileIsRestoredFromTheLastGoodCopy()
    {
        using var t = new TempDir(); var a = Store(t); a.Load();
        a.Value.Download.MaxParallel = 6; a.Save(); a.Value.Download.MaxParallel = 7; a.Save();
        File.WriteAllText(t.Combine("settings.json"), "\0\0\0\0");
        var b = Store(t); Assert.Equal(6, b.Load().Download.MaxParallel); Assert.Contains(b.Notices, n => n.Contains("restored"));
        Assert.Equal(6, Store(t).Load().Download.MaxParallel);                       // and the restored file is on disk
    }
}

public class FlagRegressionTests
{
    [Fact] public void UsersRendererChoiceBeatsTheEnginePreset()
    {
        var f = new FlagsFile { Engine = new() { Renderer = "d3d11" } }; Presets.Apply(f, Presets.All.First(p => p.Id == "vulkan"));
        Assert.Equal(["FFlagDebugGraphicsPreferVulkan"], ProfileResolver.Resolve(f, [], null).Keys);
    }

    [Fact] public void ValuelessFlagsAreSkippedNotFatal()
    {
        var f = new FlagsFile(); f.Flags["FFlagAbc"] = new(); f.Flags["FFlagArr"] = new() { Value = new JsonArray(1) };
        Assert.Empty(ProfileResolver.Resolve(f, [], null));
    }

    [Fact] public void PresetsOnlyPromiseWhatRobloxAccepts()
    {
        foreach (var p in EngineCompiler.Presets) Assert.All(p.Settings.Compile().Keys, k => Assert.Contains(k, FlagValidator.Allowlist));
        foreach (var p in Presets.All) Assert.All(p.Flags.Keys, k => Assert.Contains(k, FlagValidator.Allowlist));
    }

    [Fact] public void EverySettingSurvivesClone()
    {
        var e = new EngineSettings { Renderer = "vulkan", FpsCap = 1, Msaa = 2, QualityLevel = 3, GrassOff = true, LodDistance = 60, DisableDpiScale = true, GraySky = true, PauseVoxelizer = true, ShowFps = true, PhysicsSendRate = 5, Mtu = 600, ResendBuffer = 70, Preset = "x" };
        Assert.All(typeof(EngineSettings).GetProperties().Where(p => p.CanWrite), p => { Assert.NotNull(p.GetValue(e)); Assert.Equal(p.GetValue(e), p.GetValue(EngineCompiler.Clone(e))); });
    }
}

public class PipelineRegressionTests
{
    private static LaunchContext Cx(TempDir t, FakeCdn cdn, FlagsFile? flags = null, IReadOnlyList<Profile>? profiles = null, StateFile? state = null, Func<CancellationToken, Task>? refresh = null) => new()
    {
        Paths = new Paths(t.Path), Settings = new(), Flags = flags ?? new(), Profiles = profiles ?? [], State = state ?? new(), Mods = new(), SaveState = () => { }, SaveMods = () => { }, Http = new HttpClient(),
        MirrorOverride = [cdn.Server.Base], VersionHostsOverride = [cdn.Server.Base.ToString().TrimEnd('/')], Retry = new(2, 1, TimeSpan.FromMilliseconds(1)), RefreshCompat = refresh,
    };
    private static readonly LaunchRequest Join = LaunchRequest.Parse("roblox://experiences/start?placeId=1");

    [Fact] public async Task ProfilesCannotSmuggleInRefusedFlagsAndTheUserIsTold()
    {
        using var t = new TempDir(); using var cdn = new FakeCdn();
        var bad = new Profile { Id = "p", Match = new() { PlaceIds = [1] }, Overrides = { ["FFlagHyperionOff"] = new() { Value = true }, ["FFlagDebugSkyGray"] = new() { Value = true } } };
        var cx = Cx(t, cdn, profiles: [bad]);
        var o = await LaunchPipeline.RunAsync(cx, Join, false, null, default); o.Player.Dispose(); await o.Housekeeping;
        var text = File.ReadAllText(FlagWriter.PathFor(cx.Paths.Version(FakeCdn.Guid)));
        Assert.DoesNotContain("Hyperion", text); Assert.Contains("SkyGray", text); Assert.Contains(cx.State.LastNotices, n => n.Contains("invalid flag"));
    }

    [Fact] public async Task ANewRobloxPackageIsPlacedByTheSignedNotice()
    {
        using var t = new TempDir(); using var cdn = new FakeCdn(unknownPackage: true); // adds mystery.zip
        var st = new StateFile();
        await Assert.ThrowsAsync<UnknownPackageException>(() => LaunchPipeline.RunAsync(Cx(t, cdn, state: st), Join, false, null, default)); // still fails closed without a notice
        var cx = Cx(t, cdn, state: st, refresh: _ => { st.Compat = new() { Packages = { ["mystery.zip"] = @"content\new" } }; return Task.CompletedTask; });
        var o = await LaunchPipeline.RunAsync(cx, Join, false, null, default); o.Player.Dispose();
        Assert.Equal("y", File.ReadAllText(Path.Combine(cx.Paths.Version(FakeCdn.Guid), "content", "new", "x")));
    }

    [Theory] [InlineData(@"..\x")] [InlineData(@"C:\x")] [InlineData(@"\x")] [InlineData("a/../b")] [InlineData(@"a\\b")] [InlineData("x ")]
    public void NoticeCannotPointOutsideTheVersionFolder(string dest) => Assert.Throws<UnknownPackageException>(() => PackageMap.Resolve("brand-new.zip", new Dictionary<string, string> { ["brand-new.zip"] = dest }));

    [Fact] public void NoticeCannotRedirectAKnownPackage() => Assert.Equal("ssl", PackageMap.Resolve("ssl.zip", new Dictionary<string, string> { ["ssl.zip"] = "content" }));

    [Fact] public async Task AnUnsignedClientIsNotInstalled()
    {
        using var t = new TempDir(); using var cdn = new FakeCdn(); var paths = new Paths(t.Path); var store = new VersionStore(paths);
        var dl = new Downloader(new HttpClient(), new MirrorSelector([cdn.Server.Base]), new RetryPolicy(1, 1), false);
        var e = await Assert.ThrowsAsync<HalexException>(() => new Installer(paths, store, new PackageCache(t.Combine("c")), dl, trusted: f => Authenticode.SignedBy(f, "Roblox Corporation")).InstallAsync(FakeCdn.Guid, "", cdn.Records, 2, null, default));
        Assert.Equal("HLX-INS-030", e.Code); Assert.False(store.IsComplete(FakeCdn.Guid));
    }

    [Fact] public void AuthenticodeAcceptsAGenuineSignatureAndChecksWhoseItIs()
    {
        var signed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe"); if (!File.Exists(signed)) return;
        Assert.True(Authenticode.SignedBy(signed, "Microsoft Corporation")); Assert.False(Authenticode.SignedBy(signed, "Roblox Corporation"));
        using var t = new TempDir(); var tampered = t.Combine("x.exe"); var b = File.ReadAllBytes(signed); b[b.Length / 2] ^= 0xFF; File.WriteAllBytes(tampered, b);
        Assert.False(Authenticode.SignedBy(tampered, "Microsoft Corporation"));
    }

    [Fact] public async Task EditingPacksWhileALaunchAppliesThemIsSafe()
    {
        using var t = new TempDir(); var paths = new Paths(t.Path); var m = new ModsManifest(); const string g = "version-0123456789abcdef"; Directory.CreateDirectory(paths.Version(g));
        for (var i = 0; i < 20; i++) { var d = Path.Combine(paths.Mods, "p" + i, "content"); Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(d, i + ".png"), "x"); }
        var eng = new ModEngine(paths, m, () => { }); eng.SyncPacks(); var stop = false;
        var ui = Task.Run(() => { while (!Volatile.Read(ref stop)) lock (m) { m.Packs.Reverse(); foreach (var p in m.Packs) { p.Enabled = !p.Enabled; p.DisabledFiles.Add("x"); p.DisabledFiles.Clear(); } } });
        try { for (var i = 0; i < 30; i++) { eng.Reconcile(g); eng.Conflicts(); } } finally { Volatile.Write(ref stop, true); await ui; }
    }
}

public class PlayedGamesTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static SessionInfo S(SessionPhase p, long place, string job) => new(p, place, job, null, T0);

    [Fact] public void EachGameIsRecordedAndMenuTimeIsNot()
    {
        var l = new List<PlayedGame>(); var g = new PlayedGames(l.Add);
        g.On(S(SessionPhase.Joining, 1, "a"), T0); g.On(S(SessionPhase.InGame, 1, "a"), T0.AddMinutes(1)); g.On(S(SessionPhase.InGame, 1, "a"), T0.AddMinutes(5));
        g.On(S(SessionPhase.Left, 1, "a"), T0.AddMinutes(11));                                                                    // 10 min, then an hour in the menu
        g.On(S(SessionPhase.Joining, 2, "b"), T0.AddMinutes(71)); g.On(S(SessionPhase.InGame, 2, "b"), T0.AddMinutes(72));
        g.On(S(SessionPhase.Joining, 3, "c"), T0.AddMinutes(75)); g.On(S(SessionPhase.InGame, 3, "c"), T0.AddMinutes(76));       // teleport
        g.Close(T0.AddMinutes(80), "crash"); g.Close(T0.AddMinutes(90));
        Assert.Equal([(1L, 10d, "normal"), (2L, 3d, "normal"), (3L, 4d, "crash")], l.Select(x => (x.PlaceId!.Value, (x.End - x.Start).TotalMinutes, x.Exit)));
    }

    [Theory]
    [InlineData("[FLog::GameJoinUtil] GameJoinUtil::joinGamePostPrivateServer: x")] [InlineData("[FLog::GameJoinUtil] GameJoinUtil::initiateTeleportToReservedServer: x")] [InlineData("url https://x/Game/PlaceLauncher.ashx?request=RequestPrivateGame&placeId=1")]
    public void PrivateServersJoinedInsideTheAppAreNoticed(string line)
    {
        const string join = "[FLog::Output] ! Joining game '01234567-89ab-cdef-0123-456789abcdef' place 5 at 10.0.0.1";
        var before = new SessionTracker(); before.Apply(LogPatterns.Parse(line)!); before.Apply(LogPatterns.Parse(join)!); Assert.True(before.State.Private);
        var after = new SessionTracker(); after.Apply(LogPatterns.Parse(join)!); after.Apply(LogPatterns.Parse(line)!); Assert.True(after.State.Private);
        after.Apply(LogPatterns.Parse(join)!); Assert.False(after.State.Private);                                                 // the next, public game is public again
    }
}

public class UpdaterRegressionTests
{
    [Fact] public async Task RedirectToAnotherHostIsRefusedBeforeContact()
    {
        using var s = new TestServer(); using var t = new TempDir(); var h = AppHost.Create(new Paths(t.Path)); var evil = 0;
        s.Redirect = r => r.Url!.AbsolutePath == "/f" ? s.Base.ToString().Replace("127.0.0.1", "localhost") + "evil" : null; s.Fault = r => { if (r.Url!.AbsolutePath == "/evil") evil++; return null; };
        var u = h.UpdaterFor("a/b", "", ["127.0.0.1"], s.Base.ToString().TrimEnd('/')); var x = new Uri(s.Base, "f");
        Assert.Equal("HLX-UPD-004", (await Assert.ThrowsAsync<HalexException>(() => u.DownloadVerifiedAsync(new(new(9, 9, 9), "v", x, x, x), t.Path, default))).Code);
        Assert.Equal(0, evil);
    }

    [Fact] public async Task RateLimitIsNotUpToDate()
    {
        using var s = new TestServer { Fault = _ => 403 };
        Assert.Equal("HLX-UPD-007", (await Assert.ThrowsAsync<HalexException>(() => new SelfUpdater(new HttpClient(), "o/r", "", ["127.0.0.1"], s.Base.ToString().TrimEnd('/'), false).CheckAsync(new(1, 0, 0), false, default))).Code);
    }

    [Fact] public void BackupKeyCanSignToo()
    {
        var a = SelfUpdater.GenerateKeys(); var b = SelfUpdater.GenerateKeys(); var data = Encoding.UTF8.GetBytes("x"); var both = a.Pub + ";" + b.Pub;
        Assert.True(SelfUpdater.VerifySignature(data, SelfUpdater.Sign(data, a.Priv), both)); Assert.True(SelfUpdater.VerifySignature(data, SelfUpdater.Sign(data, b.Priv), both));
        Assert.False(SelfUpdater.VerifySignature(data, SelfUpdater.Sign(data, SelfUpdater.GenerateKeys().Priv), both));
    }

    [Fact] public void RolledBackVersionIsRemembered()
    {
        using var t = new TempDir(); var h = AppHost.Create(new Paths(t.Path)); Assert.Null(h.State.SelfUpdate.RolledBack);
        h.State.SelfUpdate.PendingFrom = "0.0.1"; for (var i = 0; i < 2; i++) Assert.False(h.RollbackIfUpdateFailed(false));
        Assert.False(h.RollbackIfUpdateFailed(false)); Assert.Null(h.State.SelfUpdate.PendingFrom); Assert.Null(h.State.SelfUpdate.RolledBack); // no .old file here, so nothing was rolled back or blamed
    }
}

[Collection("sandbox")]
public class BloxstrapImportTests
{
    [Fact] public void CopiesValidFlagsAndContentButKeepsHalexChoices()
    {
        using var t = new TempDir(); var src = t.Combine("Bloxstrap"); var mods = Path.Combine(src, "Modifications");
        Directory.CreateDirectory(Path.Combine(mods, "ClientSettings")); Directory.CreateDirectory(Path.Combine(mods, "content", "fonts"));
        File.WriteAllText(Path.Combine(mods, "ClientSettings", "ClientAppSettings.json"), "{\"FFlagDebugSkyGray\":\"True\",\"FIntDebugForceMSAASamples\":\"4\",\"BadName\":\"1\",\"FFlagHyperionX\":\"True\"}");
        File.WriteAllText(Path.Combine(mods, "content", "fonts", "a.ttf"), "font"); File.WriteAllText(Path.Combine(mods, "content", "evil.exe"), "MZ"); File.WriteAllText(Path.Combine(src, "Settings.json"), "{\"UseDiscordRichPresence\":true}");
        var f = BloxstrapImport.Scan(src)!; Assert.Equal((2, 2, 1, true), (f.Flags.Count, f.SkippedFlags, f.ModFiles.Count, f.Discord));

        var h = AppHost.Create(new Paths(t.Combine("halex"))); h.Flags.Flags["FIntDebugForceMSAASamples"] = new() { Value = 1L };
        BloxstrapImport.Apply(f, h);
        Assert.Equal("1", FlagWireFormat.ToWire(h.Flags.Flags["FIntDebugForceMSAASamples"].Value)); Assert.True(h.Flags.Flags.ContainsKey("FFlagDebugSkyGray"));
        Assert.True(h.Mods.Packs.Single().Enabled); Assert.True(File.Exists(Path.Combine(h.Paths.Mods, BloxstrapImport.PackId, "content", "fonts", "a.ttf"))); Assert.True(h.Settings.Integrations.DiscordRpc.Enabled);
        Assert.True(File.Exists(Path.Combine(mods, "content", "fonts", "a.ttf")));                                                     // source untouched
        Assert.Null(BloxstrapImport.Scan(t.Combine("nothing")));
    }
}
