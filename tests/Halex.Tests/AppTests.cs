using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Halex.App;
using Halex.Config;
using Halex.Core;

namespace Halex.Tests;

/// <summary>One WPF application on its own STA thread, shared by all UI tests (WPF allows only one per process).</summary>
public sealed class WpfFixture : IDisposable
{
    private readonly Dispatcher _d;
    public WpfFixture()
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var th = new Thread(() =>
        {
            try { var app = new Halex.App.App { ShutdownMode = ShutdownMode.OnExplicitShutdown }; app.InitializeComponent(); ready.SetResult(Dispatcher.CurrentDispatcher); Dispatcher.Run(); }
            catch (Exception e) { ready.TrySetException(e); }
        }) { IsBackground = true };
        th.SetApartmentState(ApartmentState.STA); th.Start(); _d = ready.Task.GetAwaiter().GetResult();
    }
    public Task Run(Func<Task> f) => _d.InvokeAsync(f).Task.Unwrap();
    public Task Run(Action a) => _d.InvokeAsync(a).Task;
    public void Dispose() => _d.InvokeShutdown();
}
[CollectionDefinition("sandbox", DisableParallelization = true)] public sealed class SandboxCollection : ICollectionFixture<WpfFixture>;

[Collection("sandbox")]
public class AppUiTests(WpfFixture wpf) : IDisposable
{
    private readonly TempDir _t = new();
    public void Dispose() { L.Load("en-US"); Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\HalexSandbox", false); _t.Dispose(); }

    private (AppHost, Leader) New()
    {
        var h = AppHost.Create(new Paths(_t.Path)); h.Settings.Updates.Enabled = false; // tests never ask GitHub
        h.State.FirstRunCompletedAt = "2026-01-01T00:00:00Z"; h.Settings.General.CloseToTray = false;
        return (h, new Leader(h, (Halex.App.App)Application.Current, Coordinator.Acquire(".test" + Guid.NewGuid().ToString("N"))));
    }

    private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T t) yield return t;
        foreach (var c in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()) foreach (var x in All<T>(c)) yield return x;
    }
    private static int Dialogs => Application.Current.Windows.OfType<LaunchDialog>().Count();
    private static LaunchOutcome Started() => new(Process.Start(new ProcessStartInfo("cmd.exe", "/c exit 0") { CreateNoWindow = true, UseShellExecute = false })!, "version-0123456789abcdef", [], Task.CompletedTask);

    [Theory] [InlineData("en-US")] [InlineData("es")] [InlineData("fr")] [InlineData("pt-BR")]
    public Task EveryPageOpensAndEveryControlHasANameForScreenReaders(string lang) => wpf.Run(async () =>
    {
        L.Load(lang); var (h, leader) = New();
        h.Flags.Flags["FFlagDebugSkyGray"] = new() { Value = true }; h.Flags.Flags["FFlagBroken"] = new(); h.Profiles.Add(new() { Id = "p", Name = "P" });
        var pack = Path.Combine(h.Paths.Mods, "pack", "content"); Directory.CreateDirectory(pack); File.WriteAllText(Path.Combine(pack, "a.png"), "not an image");
        var w = new SettingsWindow(h, leader) { ShowActivated = false, Left = -4000, Top = -4000, WindowStartupLocation = WindowStartupLocation.Manual }; w.Show();
        try
        {
            foreach (var page in w.PageNames.ToList())
            {
                w.Go(page); await Task.Delay(150); w.UpdateLayout();
                var nameless = All<Control>(w).Where(c => c is ToggleButton or ComboBox or TextBoxBase or ButtonBase && c.TemplatedParent is null)
                    .Where(c => string.IsNullOrWhiteSpace((UIElementAutomationPeer.CreatePeerForElement(c))?.GetName())).Select(c => c.GetType().Name).ToList();
                Assert.True(nameless.Count == 0, $"{page}: unnamed {string.Join(", ", nameless)}");
            }
        }
        finally { w.Close(); }
    });

    [Fact] public Task SearchFindsSettingsInsideAdvancedSections() => wpf.Run(() =>
    {
        var (h, leader) = New(); var w = new SettingsWindow(h, leader);
        Assert.Contains(w.Find("mirrors"), x => x.Page == "Bootstrapper"); Assert.Contains(w.Find("GRAY sky"), x => x.Page == "Engine Settings"); Assert.Empty(w.Find("zzzz"));
        w.Close();
    });

    [Fact] public Task HomeAndWelcomeRender() => wpf.Run(() =>
    {
        var (h, leader) = New(); h.State.LastNotices.Add("mod: skipped"); h.State.Registry.ContestedBy = "rival.exe";
        var w = new HomeWindow(h, leader); var text = string.Join("|", All<TextBlock>(w).Select(t => t.Text));
        Assert.Contains("mod: skipped", text); Assert.Contains("rival.exe", text); Assert.DoesNotContain("up to date", text); // never checked: don't claim it
        new WelcomeWindow(h, leader, _t.Combine("none")); w.Close();
    });

    [Fact] public Task FastLaunchLeavesNoGhostWindow() => wpf.Run(async () =>
    {
        var (h, leader) = New(); h.Settings.Launch.DialogDelayMs = 60; using var gate = new SemaphoreSlim(1);
        await new LaunchFlow(h, leader, (_, _, _) => Task.FromResult(Started())).RunAsync("roblox://placeId=1", false, gate);
        await Task.Delay(250); Assert.Equal(0, Dialogs); Assert.Equal(1, gate.CurrentCount);
    });

    [Fact] public Task SlowLaunchShowsTheWindowThenClosesIt() => wpf.Run(async () =>
    {
        var (h, leader) = New(); h.Settings.Launch.DialogDelayMs = 20; using var gate = new SemaphoreSlim(1); var seen = 0; var go = new TaskCompletionSource<LaunchOutcome>();
        var run = new LaunchFlow(h, leader, (_, _, _) => go.Task).RunAsync("roblox://placeId=1", false, gate);
        await Task.Delay(200); seen = Dialogs; go.SetResult(Started()); await run;
        Assert.Equal((1, 0), (seen, Dialogs));
    });

    [Fact] public Task ErrorsAreShownEvenWhenTheProgressWindowIsOff() => wpf.Run(async () =>
    {
        var (h, leader) = New(); h.Settings.Launch.ShowDialog = "never"; using var gate = new SemaphoreSlim(1);
        var run = new LaunchFlow(h, leader, (_, _, _) => throw new HalexException("HLX-INS-020", "disk full")).RunAsync("roblox://placeId=1", false, gate);
        await Task.Delay(150); var d = Application.Current.Windows.OfType<LaunchDialog>().Single(); Assert.Contains("HLX-INS-020", string.Join("|", All<TextBlock>(d).Select(t => t.Text)));
        d.Close(); await run;
    });

    [Fact] public Task ClosingTheProgressWindowCancelsTheLaunch() => wpf.Run(async () =>
    {
        var (h, leader) = New(); h.Settings.Launch.ShowDialog = "always"; using var gate = new SemaphoreSlim(1); var cancelled = false;
        var run = new LaunchFlow(h, leader, async (_, _, ct) => { try { await Task.Delay(5000, ct); } catch (OperationCanceledException) { cancelled = true; throw; } return Started(); }).RunAsync("roblox://placeId=1", false, gate);
        await Task.Delay(100); Application.Current.Windows.OfType<LaunchDialog>().Single().Close(); await run; Assert.True(cancelled);
    });

    [Fact] public async Task PreviewsNeverThrowOnBadImages()
    {
        File.WriteAllText(_t.Combine("a.png"), "nope"); File.WriteAllBytes(_t.Combine("b.jpg"), []);
        await wpf.Run(() => { Assert.Null(ModsPage.Thumbnail(_t.Combine("a.png"))); Assert.Null(ModsPage.Thumbnail(_t.Combine("b.jpg"))); Assert.Null(ModsPage.Thumbnail(_t.Combine("missing.png"))); Assert.Null(ModsPage.Thumbnail(_t.Combine("c.dds"))); });
    }

    [Theory] [InlineData("=cmd()", "\"'=cmd()\"")] [InlineData("a \"b\"", "\"a \"\"b\"\"\"")] [InlineData(null, "\"\"")]
    public void CsvIsSafeForSpreadsheets(string? name, string expected) => Assert.Equal(expected, HistoryPage.Csv(name));
}

public class TranslationTests
{
    [Theory] [InlineData("es")] [InlineData("fr")] [InlineData("pt-BR")]
    public void KeysExistInTheSourceAndLanguagesCoverTheSameText(string lang)
    {
        var map = L.Read(lang); Assert.NotEmpty(map);
        var src = string.Join("\n", Directory.EnumerateFiles(Path.Combine(Repo.Root(), "src"), "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(@"\obj\")).Select(File.ReadAllText));
        Assert.DoesNotContain(map.Keys, k => !src.Contains(k.Replace("\\", "\\\\").Replace("\"", "\\\""))); // a changed English sentence silently loses its translation otherwise
        Assert.Equal(L.Read("es").Keys.Order(), map.Keys.Order()); Assert.DoesNotContain(map, kv => string.IsNullOrWhiteSpace(kv.Value));
    }
}

public class UpdateServiceTests
{
    private static readonly (string Pub, string Priv) Keys = SelfUpdater.GenerateKeys();

    private static (TestServer, UpdateService, AppHost, string) New(TempDir t, bool corrupt = false)
    {
        var s = new TestServer(); var b = s.Base.ToString().TrimEnd('/'); var v = new Version(9, 0, 0); var name = SelfUpdater.ExeAssetName(v); var exe = Encoding.UTF8.GetBytes("NEW");
        var sums = Encoding.UTF8.GetBytes($"{Convert.ToHexStringLower(SHA256.HashData(exe))}  {name}\n");
        s.Files["exe"] = corrupt ? [1, 2] : exe; s.Files["sums"] = sums; s.Files["sig"] = SelfUpdater.Sign(sums, Keys.Priv);
        s.Files["repos/o/r/releases/latest"] = Encoding.UTF8.GetBytes($$"""{"tag_name":"v9.0.0","assets":[{"name":"{{name}}","browser_download_url":"{{b}}/exe"},{"name":"SHA256SUMS","browser_download_url":"{{b}}/sums"},{"name":"SHA256SUMS.sig","browser_download_url":"{{b}}/sig"}]}""");
        var h = AppHost.Create(new Paths(t.Combine("h"))); var target = t.Combine("Halex.exe"); File.WriteAllText(target, "OLD");
        return (s, new UpdateService(h, () => new SelfUpdater(new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }), "o/r", Keys.Pub, ["127.0.0.1"], b, false), target), h, target);
    }

    [Fact] public async Task ChecksDownloadsInstallsOnExitAndCanBeRolledBack()
    {
        using var t = new TempDir(); var (s, u, h, exe) = New(t); using var _ = s;
        Assert.True(u.Due); await u.CheckAsync(force: false, download: true, background: true);
        Assert.Equal(UpdateState.Ready, u.State); Assert.False(u.Due); Assert.True(u.ApplyOnExit());
        Assert.Equal(("NEW", "OLD"), (File.ReadAllText(exe), File.ReadAllText(exe + ".old"))); Assert.NotNull(h.State.SelfUpdate.PendingFrom);
        Assert.True(SelfUpdater.Rollback(exe)); Assert.Equal("OLD", File.ReadAllText(exe));
    }

    [Fact] public async Task InterruptedDownloadIsRetriedNextTimeNotInSixHours()
    {
        using var t = new TempDir(); var (s, u, h, exe) = New(t); using var _ = s; using var cts = new CancellationTokenSource();
        u.Changed += () => { if (u.State == UpdateState.Downloading) cts.Cancel(); };
        await u.CheckAsync(false, true, false, cts.Token);
        Assert.NotEqual(UpdateState.Ready, u.State); Assert.True(u.Due); Assert.False(u.ApplyOnExit()); Assert.Equal("OLD", File.ReadAllText(exe));
    }

    [Fact] public async Task AVersionThatWasRolledBackIsOfferedOnlyWhenAsked()
    {
        using var t = new TempDir(); var (s, u, h, _) = New(t); using var _s = s; h.State.SelfUpdate.RolledBack = "9.0.0";
        await u.CheckAsync(force: false, download: true); Assert.Equal(UpdateState.UpToDate, u.State);
        await u.CheckAsync(force: true); Assert.Equal(UpdateState.Available, u.State);
    }

    [Fact] public async Task CorruptDownloadAndFailedSwapLeaveTheOldBuildInCharge()
    {
        using var t = new TempDir(); var (s, u, h, exe) = New(t, corrupt: true); using var _ = s;
        await u.CheckAsync(false, true); Assert.Equal(UpdateState.Failed, u.State); Assert.False(u.ApplyOnExit()); Assert.Equal("OLD", File.ReadAllText(exe));
        using var t2 = new TempDir(); var (s2, u2, h2, exe2) = New(t2); using var _2 = s2; await u2.CheckAsync(false, true);
        using (File.Open(exe2, FileMode.Open, FileAccess.Read, FileShare.None)) Assert.False(u2.ApplyOnExit());
        Assert.Null(h2.State.SelfUpdate.PendingFrom); Assert.Equal("OLD", File.ReadAllText(exe2)); // nothing pending: a later start must not "roll back"
    }

    [Fact] public async Task TurnedOffMeansNoRequests()
    {
        using var t = new TempDir(); var (s, u, h, _) = New(t); using var _s = s; h.Settings.Updates.Enabled = false;
        await u.CheckAsync(false, true); Assert.Equal(0, s.Requests);
    }
}
