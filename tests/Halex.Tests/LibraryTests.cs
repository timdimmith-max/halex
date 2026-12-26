using System.Security.Cryptography;
using System.Text;
using System.Windows;
using Halex.App;
using Halex.Config;
using Halex.Core;
using Halex.Integrations;

namespace Halex.Tests;

public class ModLibraryTests
{
    private static LibraryMod Mod(string url, byte[] data, string path = "content/sounds/a.mp3") => new("library-x", "X", "d", "s", [new(path, url, Convert.ToHexStringLower(SHA256.HashData(data))), new("content/sounds/b.mp3", url, Convert.ToHexStringLower(SHA256.HashData(data)))]);

    [Fact] public void EveryListedModIsAllowedAndPinned()
    {
        Assert.NotEmpty(ModLibrary.All); Assert.Equal(ModLibrary.All.Count, ModLibrary.All.Select(m => m.Id).Distinct().Count());
        foreach (var m in ModLibrary.All) { Assert.Matches("^library-[a-z0-9-]{1,40}$", m.Id); foreach (var f in m.Files) { Assert.Null(ModEngine.RejectName(f.Path.Replace('/', '\\'))); Assert.StartsWith("https://", f.Url); Assert.Matches("^[0-9a-f]{64}$", f.Sha256); } }
        const string own = "https://raw.githubusercontent.com/timdimmith-max/halex/main/";
        foreach (var f in ModLibrary.All.SelectMany(m => m.Files).Where(f => f.Url.StartsWith(own))) Assert.Equal(f.Sha256, ModEngine.Hash(Path.Combine(Repo.Root(), f.Url[own.Length..])));
    }

    [Fact] public async Task InstallsVerifiedFilesAndLeavesNothingWhenOneIsWrong()
    {
        using var t = new TempDir(); using var s = new TestServer(); var p = new Paths(t.Path); var data = Encoding.UTF8.GetBytes("sound"); s.Files["a.mp3"] = data; using var http = new HttpClient();
        var bad = Mod(s.Base + "a.mp3", [1]); Assert.Equal("HLX-MOD-013", (await Assert.ThrowsAsync<HalexException>(() => ModLibrary.InstallAsync(http, p, bad, default))).Code);
        await Assert.ThrowsAsync<HalexException>(() => ModLibrary.InstallAsync(http, p, Mod(s.Base + "a.mp3", data, "../evil.mp3"), default));
        await Assert.ThrowsAsync<HttpRequestException>(() => ModLibrary.InstallAsync(http, p, Mod(s.Base + "none", data), default)); Assert.Empty(Directory.GetFileSystemEntries(p.Mods));
        var m = Mod(s.Base + "a.mp3", data); await ModLibrary.InstallAsync(http, p, m, default);
        Assert.True(ModLibrary.Installed(p, m)); Assert.Equal(data, File.ReadAllBytes(Path.Combine(p.Mods, "library-x", "content", "sounds", "b.mp3"))); Assert.Equal("X", ModPackIO.ReadMeta(Path.Combine(p.Mods, "library-x")).Name);
    }

    [Fact] public async Task TheOnlineListIsUsedButNeverTrusted()
    {
        const string ok = "https://raw.githubusercontent.com/a/b/c/x.png"; var sha = new string('a', 64);
        static LibraryMod M(string id, string path, string url, string sha) => new(id, "n", "d", "s", [new(path, url, sha)]);
        Assert.Equal(["library-ok"], ModLibrary.Usable([M("library-ok", "content/a.png", ok, sha), M("library-ok", "content/b.png", ok, sha), null, M("library-..\\x", "content/a.png", ok, sha), M("mine", "content/a.png", ok, sha),
            M("library-a", "../a.png", ok, sha), M("library-b", "content/a.exe", ok, sha), M("library-c", "content/a.png", "https://evil.example/x.png", sha), M("library-d", "content/a.png", "http://github.com/x.png", sha), M("library-e", "content/a.png", ok, "short"),
            new("library-f", "n", "d", "s", null!), new("library-g", null!, "d", "s", [new("content/a.png", ok, sha)])]).Select(m => m.Id));
        Assert.Equal(ModLibrary.All.Count, ModLibrary.Usable(ModLibrary.All).Count); // our own list passes its own rules
        using var s = new TestServer(); using var http = new HttpClient(); var before = ModLibrary.All;
        s.Files["bad.json"] = "{oops"u8.ToArray(); s.Files["empty.json"] = "[]"u8.ToArray(); s.Files["same.json"] = File.ReadAllBytes(Path.Combine(Repo.Root(), "mods", "library.json"));
        foreach (var f in new[] { "bad.json", "empty.json", "same.json", "missing.json" }) Assert.False(await ModLibrary.RefreshAsync(http, default, s.Base + f));
        Assert.Same(before, ModLibrary.All);
    }

    [Fact] public void AddingACursorSwitchesTheOtherLibraryCursorOffButNotYourOwnPacks()
    {
        var a = ModLibrary.All.First(m => m.Id == "library-cursor-2006"); var b = ModLibrary.All.First(m => m.Id == "library-cursor-dot");
        var mods = new ModsManifest { Packs = [new() { Id = a.Id, Enabled = true }, new() { Id = b.Id }, new() { Id = "library-sounds-old", Enabled = true }, new() { Id = "mine", Enabled = true }] };
        ModLibrary.Enable(mods, b); Assert.Equal([false, true, true, true], mods.Packs.Select(p => p.Enabled));
    }

    [Fact] public void PotatoOnlyUsesFlagsRobloxAcceptsAndCanBeUndone()
    {
        var p = Presets.All.Single(x => x.Id == "potato"); Assert.All(p.Flags.Keys, k => Assert.Contains(k, FlagValidator.Allowlist));
        var f = new FlagsFile(); f.Flags["FIntMine"] = new() { Value = 3L }; Presets.Apply(f, p);
        Assert.DoesNotContain(FlagValidator.ValidateAll(f.Flags), i => i.Severity == Severity.Error); Assert.Equal("1", ProfileResolver.Resolve(f, [], null)["DFIntDebugFRMQualityLevelOverride"]);
        Presets.Unapply(f, p); Assert.Equal(["FIntMine"], f.Flags.Keys);
    }
}

[Collection("sandbox")]
public class PlayHistoryTests(WpfFixture wpf) : IDisposable
{
    private readonly TempDir _t = new();
    public void Dispose() { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\HalexSandbox", false); _t.Dispose(); }

    private (AppHost, Leader) New(bool tray = false)
    {
        var h = AppHost.Create(new Paths(_t.Path)); h.Settings.Updates.Enabled = false; h.State.FirstRunCompletedAt = "2026-01-01T00:00:00Z"; h.Settings.General.CloseToTray = tray;
        return (h, new Leader(h, (Halex.App.App)Application.Current, Coordinator.Acquire(".test" + Guid.NewGuid().ToString("N"))));
    }
    private static int Visible<T>() where T : Window => Application.Current.Windows.OfType<T>().Count(w => w.IsVisible);

    [Theory] [InlineData(0, "0")] [InlineData(999, "999")] [InlineData(1000, "1K")] [InlineData(1290, "1.2K")] [InlineData(123456, "123K")] [InlineData(999999, "999K")] [InlineData(2560000, "2.5M")]
    public void PlayerCountsAreShortenedLikeRoblox(long n, string s) => Assert.Equal(s, HistoryPage.Short(n));

    [Theory] [InlineData("https://tr.rbxcdn.com/a", true)] [InlineData("http://tr.rbxcdn.com/a", false)] [InlineData("https://rbxcdn.com.evil.example/a", false)] [InlineData("https://evilrbxcdn.com/a", false)]
    public void IconsOnlyComeFromRoblox(string u, bool ok) => Assert.Equal(ok, RobloxWebClient.IsRobloxImage(new Uri(u)));

    [Fact] public async Task GameInfoIsRememberedButPlayerCountsAreNot()
    {
        using var s = new TestServer(); var b = s.Base.ToString().TrimEnd('/'); using var http = new HttpClient(); var dir = _t.Combine("games");
        s.Files["universes/v1/places/42/universe"] = "{\"universeId\":7}"u8.ToArray(); s.Files["universes/v1/places/43/universe"] = "{\"universeId\":7}"u8.ToArray();
        s.Files["v1/games"] = "{\"data\":[{\"id\":7,\"rootPlaceId\":42,\"name\":\"Cool\",\"playing\":1234}]}"u8.ToArray();
        s.Files["v1/games/icons"] = "{\"data\":[{\"targetId\":7,\"imageUrl\":\"https://evil.example/x.png\"}]}"u8.ToArray();
        GameLibrary New() => new(new RobloxWebClient(http, b, b, b, 0), dir);
        Assert.Equal(1234, (await New().RefreshAsync([42, 43, 404], default))[7]);
        var again = New(); Assert.Equal((7L, 7L, "Cool", 42L), (again.UniverseOf(42), again.UniverseOf(43), again.Game(7)!.Name, again.Game(7)!.RootPlaceId)); Assert.Null(again.UniverseOf(404)); Assert.False(File.Exists(again.IconFile(7)));
        Assert.DoesNotContain("1234", File.ReadAllText(Path.Combine(dir, "games.json")));
        s.Files.Clear(); Assert.Empty(await again.RefreshAsync([42], default)); Assert.Equal("Cool", again.Game(7)!.Name); // offline: names stay
        again.Clear(); Assert.False(Directory.Exists(dir));
    }

    [Fact] public Task PlacesOfOneGameShareATile() => wpf.Run(() =>
    {
        var (h, leader) = New(); var hist = new SessionHistory(Path.Combine(h.Paths.Config, "sessions.jsonl"), 100); var games = Path.Combine(h.Paths.Cache, "Games"); Directory.CreateDirectory(games);
        foreach (var place in new long[] { 42, 43, 99 }) hist.Append(new("i", DateTime.UtcNow, DateTime.UtcNow, place, null, null, null, 60, "normal", "v"));
        File.WriteAllText(Path.Combine(games, "games.json"), "{\"Universes\":{\"42\":7,\"43\":7},\"Games\":{\"7\":{\"Name\":\"Cool\",\"RootPlaceId\":42}}}");
        var tips = Tiles(new HistoryPage(h, leader)).Select(b => (string)b.ToolTip).Order().ToList(); Assert.Equal(["Cool", "Place 99"], tips);
    });
    private static IEnumerable<System.Windows.Controls.Button> Tiles(DependencyObject r) => LogicalTreeHelper.GetChildren(r).OfType<DependencyObject>().SelectMany(c => c is System.Windows.Controls.Button { ToolTip: string } b && b.Style == Application.Current.Resources["HalexTile"] ? [b] : Tiles(c));

    [Theory] [InlineData(false)] [InlineData(true)]
    public Task HomeAndSettingsAreNeverOpenTogether(bool tray) => wpf.Run(async () =>
    {
        var (h, leader) = New(tray); h.Settings.Integrations.GameInfoLookup.Enabled = false;
        try
        {
            leader.ShowHome(); Assert.Equal((1, 0), (Visible<HomeWindow>(), Visible<SettingsWindow>()));
            leader.ShowSettings(); Assert.Equal((0, 1), (Visible<HomeWindow>(), Visible<SettingsWindow>()));
            leader.Reopen("Appearance"); Assert.Equal((0, 1), (Visible<HomeWindow>(), Visible<SettingsWindow>())); // language change
            Application.Current.Windows.OfType<SettingsWindow>().Single(w => w.IsVisible).Close(); await Task.Delay(50); Assert.Equal((1, 0), (Visible<HomeWindow>(), Visible<SettingsWindow>()));
            leader.ShowSettings(); leader.ShowHome(); Assert.Equal((1, 0), (Visible<HomeWindow>(), Visible<SettingsWindow>())); // tray "Open Halex"
            if (!tray) return;
            Application.Current.Windows.OfType<HomeWindow>().Single(w => w.IsVisible).Close(); leader.ShowSettings(); Assert.Equal((0, 1), (Visible<HomeWindow>(), Visible<SettingsWindow>()));
            Application.Current.Windows.OfType<SettingsWindow>().Single(w => w.IsVisible).Close(); Assert.Equal((0, 0), (Visible<HomeWindow>(), Visible<SettingsWindow>())); // home was in the tray: it stays there
        }
        finally { h.Settings.General.CloseToTray = false; foreach (var w in Application.Current.Windows.OfType<Window>().ToList()) if (w is SettingsWindow or HomeWindow) w.Hide(); }
    });
}
