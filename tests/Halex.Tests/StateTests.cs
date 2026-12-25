using System.Text.Json;
using System.Text.Json.Nodes;
using Halex.Config;
using Halex.Core;
using Microsoft.Win32;

namespace Halex.Tests;

public class RegistryTests : IDisposable
{
    private readonly string _sub = @"Software\HalexTest\" + Guid.NewGuid().ToString("N");
    private readonly RegistryKey _classes;
    public RegistryTests() => _classes = Registry.CurrentUser.CreateSubKey(_sub);
    public void Dispose() { _classes.Dispose(); Registry.CurrentUser.DeleteSubKeyTree(_sub, false); }

    private static void SeedOther(RegistryKey c, string cmd)
    {
        using var k = c.CreateSubKey("roblox-player"); k.SetValue(null, "URL: Other"); k.SetValue("URL Protocol", "");
        using var i = k.CreateSubKey("DefaultIcon"); i.SetValue(null, "other.exe,0");
        using var m = k.CreateSubKey(@"shell\open\command"); m.SetValue(null, cmd);
    }

    [Fact] public void StatusMissingDriftedRegistered()
    {
        var r = new RegistryService(_classes, @"C:\h\Halex.exe"); var st = new RegistryState();
        Assert.Equal(HandlerState.Missing, r.Status("roblox-player").State);
        SeedOther(_classes, "\"C:\\other\\x.exe\" -player \"%1\"");
        Assert.Equal(HandlerState.Drifted, r.Status("roblox-player").State);
        r.Register("roblox-player", st);
        Assert.Equal(HandlerState.Registered, r.Status("roblox-player").State);
        Assert.Equal("\"C:\\h\\Halex.exe\" \"%1\"", r.Status("roblox-player").Command);
    }

    [Fact] public void BackupOnceAndRestoreRealOwner()
    {
        var other = "\"C:\\other\\x.exe\" -player \"%1\""; SeedOther(_classes, other);
        var r = new RegistryService(_classes, @"C:\h\Halex.exe"); var st = new RegistryState();
        r.Register("roblox-player", st); r.Register("roblox-player", st); // repair must not overwrite the backup with Halex's own values
        Assert.Equal(other, st.Backup["roblox-player"].Command);
        r.Unregister("roblox-player", st);
        Assert.Equal(other, r.Status("roblox-player").Command);
        using var k = _classes.OpenSubKey("roblox-player"); Assert.Equal("URL: Other", k!.GetValue(null));
    }

    [Fact] public void UnregisterRemovesKeysWhenNothingExistedBefore()
    {
        var r = new RegistryService(_classes, @"C:\h\Halex.exe"); var st = new RegistryState();
        r.Register("roblox", st); r.Unregister("roblox", st);
        Assert.Null(_classes.OpenSubKey("roblox"));
    }

    [Fact] public void UnregisterLeavesAKeyThatSomeoneElseTookOver()
    {
        var r = new RegistryService(_classes, @"C:\h\Halex.exe"); var st = new RegistryState();
        r.Register("roblox-player", st); SeedOther(_classes, "\"C:\\roblox\\launcher.exe\" %1");
        r.Unregister("roblox-player", st);
        Assert.Equal("\"C:\\roblox\\launcher.exe\" %1", r.Status("roblox-player").Command);
    }
}

public class ConfigTests
{
    [Fact] public void MissingFileGivesDefaults()
    {
        using var t = new TempDir();
        var s = new ConfigStore<Settings>(t.Combine("settings.json"), 1, t.Combine("bk"));
        Assert.Equal("LIVE", s.Load().Launch.Channel);
    }

    [Fact] public void RoundTripPreservesUnknownFields()
    {
        using var t = new TempDir(); var p = t.Combine("settings.json");
        File.WriteAllText(p, """{ "schemaVersion": 1, "futureThing": {"a":1}, "launch": { "channel": "LIVE" } }""");
        var st = new ConfigStore<Settings>(p, 1, t.Combine("bk")); st.Load(); st.Value.Versions.Keep = 3; st.Save();
        var o = JsonNode.Parse(File.ReadAllText(p))!;
        Assert.Equal(1, o["futureThing"]!["a"]!.GetValue<int>()); Assert.Equal(3, o["versions"]!["keep"]!.GetValue<int>());
    }

    [Fact] public void CorruptIsQuarantinedNotOverwritten()
    {
        using var t = new TempDir(); var p = t.Combine("flags.json"); File.WriteAllText(p, "{ not json");
        var st = new ConfigStore<FlagsFile>(p, 1, t.Combine("bk")); var v = st.Load();
        Assert.Empty(v.Flags); Assert.False(File.Exists(p)); Assert.Single(Directory.GetFiles(t.Combine("bk"), "*.corrupt-*")); Assert.NotEmpty(st.Notices);
    }

    [Fact] public void DuplicateKeysAreCorrupt()
    {
        using var t = new TempDir(); var p = t.Combine("flags.json"); File.WriteAllText(p, """{"schemaVersion":1,"flags":{},"flags":{}}""");
        var st = new ConfigStore<FlagsFile>(p, 1, t.Combine("bk")); st.Load();
        Assert.NotEmpty(st.Notices);
    }

    [Fact] public void NewerSchemaIsReadOnlyAndUntouched()
    {
        using var t = new TempDir(); var p = t.Combine("settings.json"); var text = """{"schemaVersion":9,"launch":{"channel":"LIVE"},"x":1}""";
        File.WriteAllText(p, text);
        var st = new ConfigStore<Settings>(p, 1, t.Combine("bk")); st.Load();
        Assert.True(st.ReadOnly); Assert.Throws<InvalidOperationException>(st.Save); Assert.Equal(text, File.ReadAllText(p));
    }

    [Fact] public void MigrationRunsBacksUpAndStampsVersion()
    {
        using var t = new TempDir(); var p = t.Combine("settings.json");
        File.WriteAllText(p, """{"schemaVersion":1,"launch":{"channel":"old"}}""");
        Func<JsonObject, JsonObject> m1 = o => { o["launch"]!["channel"] = "LIVE"; return o; };
        var st = new ConfigStore<Settings>(p, 2, t.Combine("bk"), [m1]);
        var v = st.Load();
        Assert.Equal("LIVE", v.Launch.Channel); Assert.Equal(2, JsonNode.Parse(File.ReadAllText(p))!["schemaVersion"]!.GetValue<int>());
        Assert.Single(Directory.GetFiles(t.Combine("bk"), "settings.v1.*"));
    }

    [Fact] public void MigrationCountGuard() =>
        Assert.Throws<InvalidOperationException>(() => new ConfigStore<Settings>("x", 3, "b", []));
}

public class FlagTests
{
    private static FlagEntry E(object v, bool on = true) => new() { Value = Presets.ToNode(v), Enabled = on };

    [Theory]
    [InlineData("DFIntTaskSchedulerTargetFps", 240L, 0)]
    [InlineData("FFlagSomething", true, 0)]
    [InlineData("FFlagSomething", "True", 0)]
    [InlineData("FFlagSomething", "banana", 1)]
    [InlineData("DFIntX", "abc", 1)]
    [InlineData("FStringName", "ok", 0)]
    [InlineData("BadPrefixFlag", true, 1)]
    [InlineData("FFlagDisableHyperionCheck", true, 1)]
    [InlineData("FFlagBypassIntegrity", true, 1)]
    [InlineData("x", true, 1)]
    public void Validates(string name, object v, int errors) =>
        Assert.Equal(errors, FlagValidator.Validate(name, E(v)).Count(i => i.Severity == Severity.Error));

    [Fact] public void DetectsConflictingRenderers()
    {
        var d = new Dictionary<string, FlagEntry> { ["FFlagDebugGraphicsPreferD3D11"] = E(true), ["FFlagDebugGraphicsPreferVulkan"] = E(true) };
        Assert.Contains(FlagValidator.ValidateAll(d), i => i.Message.Contains("conflicting"));
        d["FFlagDebugGraphicsPreferVulkan"].Enabled = false;
        Assert.DoesNotContain(FlagValidator.ValidateAll(d), i => i.Message.Contains("conflicting"));
    }

    [Fact] public void WireFormatMatchesClientFile()
    {
        Assert.Equal("True", FlagWireFormat.ToWire(Presets.ToNode(true)));
        Assert.Equal("False", FlagWireFormat.ToWire(Presets.ToNode(false)));
        Assert.Equal("240", FlagWireFormat.ToWire(Presets.ToNode(240L)));
        Assert.Equal("abc", FlagWireFormat.ToWire(Presets.ToNode("abc")));
    }

    [Fact] public void PresetApplyUnapplyKeepsUserFlags()
    {
        var f = new FlagsFile(); var p = Presets.All.First(x => x.Id == "vulkan");
        Presets.Apply(f, p); Assert.Equal("preset:vulkan", f.Flags["FFlagDebugGraphicsPreferVulkan"].Source);
        f.Flags["FFlagDebugGraphicsPreferVulkan"].Source = "user"; // user took ownership
        Presets.Unapply(f, p); Assert.True(f.Flags.ContainsKey("FFlagDebugGraphicsPreferVulkan"));
        Presets.Apply(f, Presets.All.First(x => x.Id == "d3d11")); Presets.Unapply(f, Presets.All.First(x => x.Id == "d3d11"));
        Assert.False(f.Flags.ContainsKey("FFlagDebugGraphicsPreferD3D11"));
    }

    [Fact] public void ProfileResolution()
    {
        var f = new FlagsFile(); f.Flags["DFIntA"] = E(1L); f.Flags["FFlagB"] = E(true); f.Flags["FFlagOff"] = E(true, false);
        var lo = new Profile { Id = "lo", Priority = 1, Match = new() { PlaceIds = [5] }, Overrides = { ["DFIntA"] = E(2L) } };
        var hi = new Profile { Id = "hi", Priority = 9, Match = new() { PlaceIds = [5] }, Overrides = { ["DFIntA"] = E(3L) }, Removals = ["FFlagB"] };
        var r = ProfileResolver.Resolve(f, [lo, hi], 5);
        Assert.Equal(["DFIntA"], r.Keys); Assert.Equal("3", r["DFIntA"]);
        Assert.Equal(["DFIntA", "FFlagB"], ProfileResolver.Resolve(f, [lo, hi], 6).Keys);
        Assert.Equal(["DFIntA", "FFlagB"], ProfileResolver.Resolve(f, [lo, hi], null).Keys);
    }

    [Fact] public void RawImport()
    {
        var d = FlagValidator.ParseRaw("""{ "FFlagA": "True", "DFIntB": 5 }""");
        Assert.Equal(2, d.Count);
        Assert.Throws<FormatException>(() => FlagValidator.ParseRaw("""{ "FFlagA": true, "FFlagA": false }"""));
        Assert.Throws<FormatException>(() => FlagValidator.ParseRaw("""{ "FFlagA": [1] }"""));
        Assert.Throws<FormatException>(() => FlagValidator.ParseRaw("[1]"));
        Assert.Throws<FormatException>(() => FlagValidator.ParseRaw(new string('x', 300_000)));
    }

    [Fact] public void WriterIsDeterministicAndEmptyRemoves()
    {
        using var t = new TempDir();
        var a = new Dictionary<string, string> { ["FFlagZ"] = "True", ["DFIntA"] = "1" };
        FlagWriter.Write(t.Path, a); var one = File.ReadAllText(FlagWriter.PathFor(t.Path));
        FlagWriter.Write(t.Path, a.Reverse().ToDictionary(k => k.Key, k => k.Value));
        Assert.Equal(one, File.ReadAllText(FlagWriter.PathFor(t.Path)));
        Assert.True(one.IndexOf("DFIntA") < one.IndexOf("FFlagZ"));
        FlagWriter.Write(t.Path, new Dictionary<string, string>());
        Assert.False(File.Exists(FlagWriter.PathFor(t.Path)));
    }
}

public class UninstallTests : IDisposable
{
    private readonly string _sub = @"Software\HalexTest\" + Guid.NewGuid().ToString("N");
    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_sub, false);

    [Fact] public void RestoresPreviousOwnerKeepsUserDataUnlessPurge()
    {
        using var t = new TempDir(); var paths = new Paths(t.Path);
        using var classes = Registry.CurrentUser.CreateSubKey(_sub + @"\classes");
        using (var k = classes.CreateSubKey(@"roblox-player\shell\open\command")) k.SetValue(null, @"""C:\other.exe"" -player ""%1""");
        var reg = new RegistryService(classes, @"C:\h\Halex.exe"); var st = new RegistryState();
        reg.Register("roblox-player", st);
        foreach (var d in new[] { paths.Versions, paths.Cache, paths.Config, paths.Mods }) Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(paths.Config, "settings.json"), "{}");

        var log = SelfInstall.Uninstall(paths, reg, st, purge: false, selfDelete: false, uninstallKey: _sub + @"\uninstall");
        Assert.Equal(@"""C:\other.exe"" -player ""%1""", reg.Status("roblox-player").Command);
        Assert.False(Directory.Exists(paths.Versions)); Assert.True(File.Exists(Path.Combine(paths.Config, "settings.json"))); Assert.Contains(log, l => l.Contains("kept Config"));

        SelfInstall.Uninstall(paths, reg, st, purge: true, selfDelete: false, uninstallKey: _sub + @"\uninstall");
        Assert.False(Directory.Exists(paths.Config));
    }
}

public class CanaryTests
{
    // Live-endpoint contract checks. Opt-in: set HALEX_CANARY=1 (nightly CI does). Silent pass otherwise so offline dev builds stay green.
    private static bool Off => Environment.GetEnvironmentVariable("HALEX_CANARY") != "1";

    [Fact] public async Task VersionApiManifestAndMirrorsStillMatchOurAssumptions()
    {
        if (Off) return;
        using var http = new HttpClient();
        var v = await new VersionResolver(http).ResolveAsync("LIVE", false, default);
        foreach (var host in new[] { "setup.rbxcdn.com", "setup-aws.rbxcdn.com", "setup-ak.rbxcdn.com" })
        {
            var manifest = PackageManifest.Parse(await http.GetStringAsync($"https://{host}/{v.Guid}-rbxPkgManifest.txt"));
            foreach (var r in manifest.Where(r => !PackageMap.IsIgnored(r.Name))) PackageMap.Resolve(r.Name); // new package => canary fails => we notice before users do
            var head = await http.SendAsync(new HttpRequestMessage(HttpMethod.Head, $"https://{host}/{v.Guid}-{manifest[0].Name}"));
            Assert.True(head.IsSuccessStatusCode, host); Assert.Contains("bytes", head.Headers.AcceptRanges);
        }
    }

    [Fact] public async Task ClientSettingsRejectsNonLiveChannelsAnonymously()
    {
        if (Off) return;
        using var http = new HttpClient();
        await Assert.ThrowsAsync<DownloadException>(() => new VersionResolver(http).ResolveAsync("production", false, default));
    }
}

[Collection("sandbox")]
public class SandboxTests
{
    [Fact] public void NonDefaultRootNeverTouchesRealHandlers()
    {
        using var t = new TempDir();
        string? Real() => (Registry.CurrentUser.OpenSubKey(@"Software\Classes\roblox-player\shell\open\command")?.GetValue(null)) as string;
        var before = Real();
        var h = AppHost.Create(new Paths(t.Path));
        try
        {
            Assert.True(h.Sandboxed);
            h.RegisterAll();
            Assert.Equal(HandlerState.Registered, h.Registry.Status("roblox-player").State);
            Assert.Equal(before, Real());                                                            // real key unchanged
            Assert.Null(Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\HalexSandboxCheck"));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(@"Software\HalexSandbox", false); }
    }
}
