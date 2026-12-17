using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Halex.Config;
using Halex.Core;

namespace Halex.Tests;

internal static class Repo
{
    public static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Halex.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("repo root not found");
    }
}

public class GoldenConfigTests
{
    private static string Fx(string version, string file) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "config", version, file);

    /// <summary>Every field of the stored file must survive load → save → load unchanged (unknown fields included).</summary>
    private static void RoundTrips<T>(string file, int current) where T : class, IVersioned, new()
    {
        using var t = new TempDir(); var path = t.Combine(file); File.Copy(Fx("v1", file), path);
        var store = new ConfigStore<T>(path, current, t.Combine("bk")); store.Load();
        Assert.Empty(store.Notices); Assert.False(store.ReadOnly);
        store.Save();
        var before = JsonNode.Parse(File.ReadAllText(Fx("v1", file)))!; var after = JsonNode.Parse(File.ReadAllText(path))!;
        AssertSubset(before, after, file);
    }

    private static void AssertSubset(JsonNode expected, JsonNode? actual, string path)
    {
        switch (expected)
        {
            case JsonObject o:
                var a = Assert.IsType<JsonObject>(actual);
                foreach (var (k, v) in o) { Assert.True(a.ContainsKey(k), $"{path}.{k} lost on round trip"); if (v is not null) AssertSubset(v, a[k], $"{path}.{k}"); else Assert.Null(a[k]); }
                break;
            case JsonArray arr:
                var aa = Assert.IsType<JsonArray>(actual); Assert.Equal(arr.Count, aa.Count);
                for (var i = 0; i < arr.Count; i++) AssertSubset(arr[i]!, aa[i], $"{path}[{i}]");
                break;
            default: Assert.True(JsonNode.DeepEquals(expected, actual), $"{path}: {expected.ToJsonString()} != {actual?.ToJsonString()}"); break;
        }
    }

    [Fact] public void SettingsV1() => RoundTrips<Settings>("settings.json", Settings.Current);
    [Fact] public void FlagsV1() => RoundTrips<FlagsFile>("flags.json", FlagsFile.Current);
    [Fact] public void StateV1() => RoundTrips<StateFile>("state.json", StateFile.Current);
    [Fact] public void ModsManifestV1() => RoundTrips<ModsManifest>("mods_manifest.json", ModsManifest.Current);
    [Fact] public void ProfileV1() => RoundTrips<Profile>("profile.json", Profile.Current);

    [Fact] public void EveryReleasedSchemaVersionHasFixturesAndNoneIsMissingAMigration()
    {
        // Bumping a Current constant without adding fixtures for the new version (and a migration for the old) fails here.
        var versions = Directory.GetDirectories(Path.Combine(AppContext.BaseDirectory, "Fixtures", "config")).Select(d => int.Parse(Path.GetFileName(d)[1..])).ToList();
        var current = new[] { Settings.Current, FlagsFile.Current, StateFile.Current, ModsManifest.Current, Profile.Current };
        Assert.All(current, c => Assert.Contains(c, versions));
        Assert.Equal(versions.Max(), current.Max());
    }

    [Fact] public void FixtureSchemaVersionsMatchTheirFolder() =>
        Assert.All(Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures", "config", "v1")), f => Assert.Equal(1, JsonNode.Parse(File.ReadAllText(f))!["schemaVersion"]!.GetValue<int>()));
}

public class RepoHygieneTests
{
    [Fact] public void CommittedSchemasMatchTheModels()
    {
        var dir = Path.Combine(Repo.Root(), "schemas");
        foreach (var (name, text) in SchemaExport.All())
        {
            var f = Path.Combine(dir, name);
            Assert.True(File.Exists(f), $"{name} missing: run `halex-cli schemas schemas`");
            Assert.True(File.ReadAllText(f).Replace("\r\n", "\n") == text, $"{name} is out of date: run `halex-cli schemas schemas`");
        }
    }

    [Fact] public void SchemaExportWorksAfterTheSharedOptionsWereAlreadyUsed()
    {
        _ = System.Text.Json.JsonSerializer.Serialize(new Settings(), Json.Options); // locks Json.Options, as any earlier test/run would
        Assert.Equal(5, SchemaExport.All().Count);
    }

    [Fact] public void EveryErrorCodeInSourceIsDocumented()
    {
        var doc = File.ReadAllText(Path.Combine(Repo.Root(), "docs", "errors.md"));
        var codes = Directory.EnumerateFiles(Path.Combine(Repo.Root(), "src"), "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains("\\obj\\") && !f.Contains("\\bin\\"))
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"HLX-[A-Z]+-\d+").Select(m => m.Value)).Distinct().ToList();
        Assert.NotEmpty(codes);
        Assert.All(codes, c => Assert.Contains(c, doc));
    }

    [Fact] public void NoSecretsOrKeysInTheRepoTree()
    {
        var root = Repo.Root();
        foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Where(f => !f.Contains("\\obj\\") && !f.Contains("\\bin\\") && !f.Contains("\\out\\") && !f.Contains("\\.git\\") && !f.EndsWith("ReleaseReadinessTests.cs") && !f.EndsWith(".exe") && !f.EndsWith(".png") && !f.EndsWith(".ico") && !f.EndsWith(".jpeg")))
        {
            var t = File.ReadAllText(f);
            Assert.DoesNotContain("BEGIN PRIVATE KEY", t); Assert.DoesNotContain("signing-key.txt\"", t.Replace("%USERPROFILE%\\.halex\\signing-key.txt", ""));
        }
    }
}

public class KillSwitchTests
{
    private static (TestServer, SelfUpdater) Server(string? compatJson, bool badSig = false)
    {
        var s = new TestServer(); var b = s.Base.ToString().TrimEnd('/'); var keys = SelfUpdater.GenerateKeys();
        var assets = new List<string>();
        if (compatJson is not null)
        {
            var data = Encoding.UTF8.GetBytes(compatJson); s.Files["dl/compat"] = data;
            s.Files["dl/compatsig"] = SelfUpdater.Sign(data, badSig ? SelfUpdater.GenerateKeys().Priv : keys.Priv);
            assets.Add($"{{\"name\":\"compat.json\",\"browser_download_url\":\"{b}/dl/compat\"}}"); assets.Add($"{{\"name\":\"compat.json.sig\",\"browser_download_url\":\"{b}/dl/compatsig\"}}");
        }
        s.Files["repos/o/r/releases/latest"] = Encoding.UTF8.GetBytes($"{{\"tag_name\":\"v1.0.0\",\"assets\":[{string.Join(",", assets)}]}}");
        return (s, new SelfUpdater(new HttpClient(), "o/r", keys.Pub, ["127.0.0.1"], b, false));
    }

    [Fact] public async Task SignedNoticeIsAccepted()
    {
        var (s, u) = Server("{\"schemaVersion\":1,\"disable\":[\"multiInstance\",\"mods\"],\"message\":\"Roblox changed its rules.\"}"); using var _ = s;
        var c = await u.FetchCompatAsync(default);
        Assert.Equal(["multiInstance", "mods"], c!.Disable); Assert.Equal("Roblox changed its rules.", c.Message);
    }

    [Fact] public async Task BadSignatureOrMissingNoticeIsIgnored()
    {
        var (s1, u1) = Server("{\"schemaVersion\":1,\"disable\":[\"mods\"],\"message\":\"x\"}", badSig: true); using var _1 = s1;
        Assert.Null(await u1.FetchCompatAsync(default));
        var (s2, u2) = Server(null); using var _2 = s2;
        Assert.Null(await u2.FetchCompatAsync(default));
    }

    [Fact] public async Task DisabledFeaturesAreOffInThePipeline()
    {
        using var t = new TempDir(); using var cdn = new FakeCdn();
        var cx = new LaunchContext
        {
            Paths = new Paths(t.Path), Settings = new(), Flags = new(), Profiles = [], State = new() { Compat = new() { Disable = ["mods", "flags"] } }, Mods = new(),
            SaveState = () => { }, SaveMods = () => { }, Http = new HttpClient(), MirrorOverride = [cdn.Server.Base], VersionHostsOverride = [cdn.Server.Base.ToString().TrimEnd('/')], Retry = new(2, 1, TimeSpan.FromMilliseconds(1)),
        };
        Presets.Apply(cx.Flags, Presets.All.First(p => p.Id == "unlock-fps"));
        Directory.CreateDirectory(Path.Combine(cx.Paths.Mods, "cool", "content", "sounds")); File.WriteAllText(Path.Combine(cx.Paths.Mods, "cool", "content", "sounds", "ouch.ogg"), "MOD");
        new ModEngine(cx.Paths, cx.Mods, () => { }).SyncPacks(); cx.Mods.Packs[0].Enabled = true;
        var o = await LaunchPipeline.RunAsync(cx, LaunchRequest.Parse("roblox://experiences/start?placeId=1"), false, null, default); o.Player.Dispose();
        var dir = cx.Paths.Version(FakeCdn.Guid);
        Assert.False(File.Exists(FlagWriter.PathFor(dir)));                                                       // flags off
        Assert.Equal("OGG-ORIGINAL", File.ReadAllText(Path.Combine(dir, "content", "sounds", "ouch.ogg")));         // mods off
    }

    [Fact] public void CompatStateOffIsCaseInsensitive() => Assert.True(new CompatState { Disable = ["MultiInstance"] }.Off("multiinstance"));
}

public class RollbackTests
{
    [Fact] public void RollbackRestoresThePreviousBuild()
    {
        using var t = new TempDir(); var exe = t.Combine("Halex.exe");
        File.WriteAllText(exe, "BAD"); File.WriteAllText(exe + ".old", "GOOD");
        Assert.True(SelfUpdater.Rollback(exe));
        Assert.Equal("GOOD", File.ReadAllText(exe)); Assert.Equal("BAD", File.ReadAllText(exe + ".bad")); Assert.False(File.Exists(exe + ".old"));
        Assert.False(SelfUpdater.Rollback(exe)); // nothing left to roll back to
    }

    [Fact] public void HostTracksPendingUpdateAndClearsItWhenHealthy()
    {
        using var t = new TempDir(); var h = AppHost.Create(new Paths(t.Path));
        h.State.SelfUpdate.PendingFrom = "0.1.0"; h.State.SelfUpdate.StartAttempts = 0;
        Assert.False(h.RollbackIfUpdateFailed(crashed: false)); Assert.Equal(1, h.State.SelfUpdate.StartAttempts);   // attempt 1: give it a chance
        h.MarkHealthy();
        Assert.Null(h.State.SelfUpdate.PendingFrom); Assert.Equal(0, h.State.SelfUpdate.StartAttempts);
        Assert.False(h.RollbackIfUpdateFailed(crashed: true));                                                         // not pending: nothing happens
    }
}

public class CrashInjectionTests
{
    private const string G = "version-0123456789abcdef";

    [Fact] public void CrashBetweenWriteAheadAndCommitConvergesOnNextRun()
    {
        using var t = new TempDir(); var paths = new Paths(t.Path); var m = new ModsManifest(); var dir = paths.Version(G);
        Directory.CreateDirectory(Path.Combine(dir, "content", "sounds")); File.WriteAllText(Path.Combine(dir, "content", "sounds", "ouch.ogg"), "ORIGINAL");
        var pack = Path.Combine(paths.Mods, "p", "content", "sounds"); Directory.CreateDirectory(pack); File.WriteAllText(Path.Combine(pack, "ouch.ogg"), "MOD"); File.WriteAllText(Path.Combine(pack, "new.ogg"), "NEW");

        // "disk": what was last successfully saved. A crash means the process dies, so memory is lost and only this survives.
        var disk = ""; var saves = 0;
        var crashing = new ModEngine(paths, m, () => { if (++saves == 2) throw new IOException("power loss"); disk = System.Text.Json.JsonSerializer.Serialize(m, Json.Options); }); // 1st save = write-ahead, 2nd = commit
        crashing.SyncPacks(); m.Packs[0].Enabled = true; disk = System.Text.Json.JsonSerializer.Serialize(m, Json.Options);
        Assert.Throws<IOException>(() => crashing.Reconcile(G));
        m = System.Text.Json.JsonSerializer.Deserialize<ModsManifest>(disk, Json.Options)!;      // next launch reads the journal from disk
        Assert.Equal("pending", m.Applied!.State);                                               // it says "in progress"

        var ok = new ModEngine(paths, m, () => { });
        var r = ok.Reconcile(G);
        Assert.Equal("committed", m.Applied!.State);
        Assert.Equal("MOD", File.ReadAllText(Path.Combine(dir, "content", "sounds", "ouch.ogg"))); Assert.True(File.Exists(Path.Combine(dir, "content", "sounds", "new.ogg")));
        m.Packs[0].Enabled = false; ok.Reconcile(G);                                   // and the originals still come back byte-identical
        Assert.Equal("ORIGINAL", File.ReadAllText(Path.Combine(dir, "content", "sounds", "ouch.ogg"))); Assert.False(File.Exists(Path.Combine(dir, "content", "sounds", "new.ogg")));
    }

    [Fact] public async Task CrashInTheMiddleOfAnInstallLeavesNothingLaunchable()
    {
        using var t = new TempDir(); using var cdn = new FakeCdn(); var paths = new Paths(t.Path); var store = new VersionStore(paths);
        var cache = new PackageCache(paths.Cache + "\\Packages");
        // the 2nd package request dies hard, as if the process were killed mid-install
        cdn.Server.Fault = r => r.Url!.AbsolutePath.Contains("content-textures2") ? 500 : null;
        var dl = new Downloader(new HttpClient(), new MirrorSelector([cdn.Server.Base]), new RetryPolicy(1, 1, TimeSpan.FromMilliseconds(1)), false);
        await Assert.ThrowsAnyAsync<Exception>(() => new Installer(paths, store, cache, dl).InstallAsync(FakeCdn.Guid, "", cdn.Records, 2, null, default));
        Assert.False(store.IsComplete(FakeCdn.Guid)); Assert.Empty(Directory.Exists(paths.Versions) ? Directory.GetDirectories(paths.Versions, ".staging-*") : []);
        cdn.Server.Fault = null;                                                      // next attempt resumes and completes
        Assert.True(await new Installer(paths, store, cache, dl).InstallAsync(FakeCdn.Guid, "", cdn.Records, 2, null, default)); Assert.True(store.IsComplete(FakeCdn.Guid));
    }
}
