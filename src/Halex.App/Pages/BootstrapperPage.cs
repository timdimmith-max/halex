using System.Windows;
using System.Windows.Controls;
using Halex.Config;
using Halex.Core;
using Serilog;
using Wpf.Ui.Controls;

namespace Halex.App;

internal sealed class BootstrapperPage : UserControl
{
    private readonly AppHost _h; private readonly Leader _leader;
    private StackPanel _body = new();

    public BootstrapperPage(AppHost h, Leader leader) { _h = h; _leader = leader; Build(); }

    private static void Open(string p) { Directory.CreateDirectory(p); System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(p) { UseShellExecute = true })?.Dispose(); }
    private static string Shorten(string? s) => s is null ? "" : s.Length > 80 ? s[..77] + "…" : s;

    private void Build()
    {
        Content = Ui.Page("Bootstrapper", "Configure what Halex does when launching Roblox.", out _body);
        var s = _h.Settings;

        _body.Children.Add(Ui.Section("Roblox links"));
        var reg = _h.Registry; var any = false;
        foreach (var scheme in RegistryService.Schemes)
        {
            var st = reg.Status(scheme); any |= st.State != HandlerState.Registered;
            _body.Children.Add(Ui.Card(scheme, st.State switch { HandlerState.Registered => "Opens with Halex", HandlerState.Missing => "Not set up", _ => "Opens with another launcher: " + Shorten(st.Command) }, null,
                st.State == HandlerState.Registered ? SymbolRegular.CheckmarkCircle24 : SymbolRegular.Warning24));
        }
        _body.Children.Add(Ui.Buttons("Launcher registration", "Per-user only (no admin needed). If Roblox's own updater takes the links back, Halex repairs it the next time it starts.",
            (any ? "Make Halex my launcher" : "Re-apply", Register, any), ("Restore previous launcher", Restore, false)));

        _body.Children.Add(Ui.Section("Launching"));
        _body.Children.Add(Ui.Choice("Progress window", "whenWorking shows it only if starting takes a moment, so normal launches show nothing.", ["always", "whenWorking", "never"], s.Launch.ShowDialog, v => { s.Launch.ShowDialog = v; _h.SaveSettings(); }));
        _body.Children.Add(Ui.Toggle("Apply FastFlags and engine settings", "Writes your flags and Engine Settings into Roblox each launch.", s.Flags.Enabled, v => { s.Flags.Enabled = v; _h.SaveSettings(); }));
        _body.Children.Add(Ui.Toggle("Apply mods", "Applies your enabled mod packs each launch.", s.Mods.Enabled, v => { s.Mods.Enabled = v; _h.SaveSettings(); }));
        _body.Children.Add(Ui.Toggle("Keep launching when a custom flag is invalid", "Skip the bad flags instead of stopping.", s.Launch.LaunchAnywayOnFlagError, v => { s.Launch.LaunchAnywayOnFlagError = v; _h.SaveSettings(); }));

        _body.Children.Add(Ui.Section("Installed Roblox"));
        var store = new VersionStore(_h.Paths); var vs = store.List();
        if (vs.Count == 0) _body.Children.Add(Ui.Note("Nothing installed yet. Join a game from the Roblox website and Halex installs it."));
        foreach (var g in vs) { var m = store.ReadMarker(g); _body.Children.Add(Ui.Card(g, $"{(m?.SizeBytes ?? 0) / 1048576} MB  ·  installed {m?.CompletedAt[..10]}" + (g == _h.State.CurrentVersion ? "  ·  current" : ""), null, SymbolRegular.Box24)); }
        _body.Children.Add(Ui.Toggle("Remove old versions after launching", "Keeps the newest versions you choose below.", s.Versions.PruneAfterLaunch, v => { s.Versions.PruneAfterLaunch = v; _h.SaveSettings(); }));
        _body.Children.Add(Ui.Number("Older versions to keep", "0–5.", s.Versions.Keep, 0, 5, v => { s.Versions.Keep = (int)v; _h.SaveSettings(); }));

        _body.Children.Add(Ui.Advanced(AdvancedContent(store, vs)));
    }

    private UIElement[] AdvancedContent(VersionStore store, IReadOnlyList<string> vs)
    {
        var s = _h.Settings; var cache = new PackageCache(Path.Combine(_h.Paths.Cache, "Packages"));
        long Dir(string d) => Directory.Exists(d) ? Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).Sum(f => { try { return new FileInfo(f).Length; } catch (IOException) { return 0L; } }) : 0;
        var mirrors = Ui.Editor(70); mirrors.Text = string.Join("\n", s.Download.Mirrors);
        mirrors.LostFocus += (_, _) =>
        {
            var list = mirrors.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => x.ToLowerInvariant()).Distinct().ToList();
            if (list.Count == 0 || list.Any(x => !System.Text.RegularExpressions.Regex.IsMatch(x, @"^[a-z0-9-]+\.rbxcdn\.com$"))) { Ui.Info("Mirrors must be hostnames ending in .rbxcdn.com, one per line. Not saved."); mirrors.Text = string.Join("\n", s.Download.Mirrors); return; }
            s.Download.Mirrors = list; _h.SaveSettings();
        };
        var list2 = new List<UIElement>
        {
            Ui.Section("Link handling"),
            Ui.Toggle("Handle roblox-player: links", null, s.Registry.HandleRobloxPlayer, v => { s.Registry.HandleRobloxPlayer = v; _h.SaveSettings(); }),
            Ui.Toggle("Handle roblox:// links", null, s.Registry.HandleRoblox, v => { s.Registry.HandleRoblox = v; _h.SaveSettings(); }),
            Ui.Toggle("Re-claim links automatically", "When another launcher takes them, Halex takes them back at its next start.", s.Registry.AutoRepair, v => { s.Registry.AutoRepair = v; _h.SaveSettings(); }),
            Ui.Section("Roblox channel"),
            Ui.Text("Channel", "LIVE is the normal release. Other channels are usually refused by Roblox for anonymous clients.", s.Launch.Channel, t => { if (System.Text.RegularExpressions.Regex.IsMatch(t, @"^[A-Za-z0-9._-]{1,64}$")) { s.Launch.Channel = t; _h.SaveSettings(); } }, 160),
            Ui.Toggle("Fall back to LIVE if the channel isn't available", null, s.Launch.ChannelFallbackToProduction, v => { s.Launch.ChannelFallbackToProduction = v; _h.SaveSettings(); }),
            Ui.Section("Downloads"),
            Ui.Number("Parallel downloads", "1–8. Drops to 2 automatically if a mirror rate-limits.", s.Download.MaxParallel, 1, 8, v => { s.Download.MaxParallel = (int)v; _h.SaveSettings(); }),
            Ui.Number("Bandwidth limit (KB/s)", "0 = unlimited.", s.Download.BandwidthLimitKBps, 0, 1_000_000, v => { s.Download.BandwidthLimitKBps = (int)v; _h.SaveSettings(); }, 500, 150),
            Ui.Number("Retries per mirror", "1–6.", s.Download.RetryAttempts, 1, 6, v => { s.Download.RetryAttempts = (int)v; _h.SaveSettings(); }),
            Ui.Number("Give up on a stalled download after (s)", "5–120.", s.Download.StallSeconds, 5, 120, v => { s.Download.StallSeconds = (int)v; _h.SaveSettings(); }),
            Ui.Card("Mirrors", "Fastest tried first. One per line, *.rbxcdn.com only."), mirrors,
            Ui.Number("Cached packages for newest versions", "1 keeps updates fast without wasting disk.", s.Download.PackageCacheVersions, 1, 5, v => { s.Download.PackageCacheVersions = (int)v; _h.SaveSettings(); }),
            Ui.Section("Disk"),
            Ui.Card("Disk usage", $"Installed versions: {vs.Sum(g => store.ReadMarker(g)?.SizeBytes ?? 0) / 1048576} MB  ·  package cache: {cache.SizeBytes() / 1048576} MB  ·  mods: {Dir(_h.Paths.Mods) / 1048576} MB  ·  logs: {Dir(_h.Paths.Logs) / 1024} KB"),
            Ui.Buttons("Caches", "The package cache lets updates download only what changed. Clearing is safe.", ("Clear package cache", () => { cache.Clear(); Build(); }, false), ("Clear mod hash cache", () => { var f = Path.Combine(_h.Paths.Cache, "hashcache.json"); if (File.Exists(f)) File.Delete(f); Build(); }, false)),
            Ui.Action("Force Roblox reinstallation", "Removes the installed Roblox so the next launch downloads a fresh copy (cached packages make it quick).", "Reinstall next launch", ReinstallNext),
            Ui.Buttons("Open folders", null, ("Versions", () => Open(_h.Paths.Versions), false), ("Config", () => Open(_h.Paths.Config), false), ("Cache", () => Open(_h.Paths.Cache), false), ("Logs", () => Open(_h.Paths.Logs), false)),
            Ui.Section("Window & safety"),
            Ui.Number("Show progress window after (ms)", "0–5000.", s.Launch.DialogDelayMs, 0, 5000, v => { s.Launch.DialogDelayMs = (int)v; _h.SaveSettings(); }, 50),
            Ui.Toggle("Strict link checking", "Rejects Roblox links with unknown fields or non-roblox.com addresses. Recommended.", s.Launch.StrictUri, v => { s.Launch.StrictUri = v; _h.SaveSettings(); }),
            Ui.Toggle("Free memory while Halex waits in the background", null, s.Versions.TrimMemoryWhileIdle, v => { s.Versions.TrimMemoryWhileIdle = v; _h.SaveSettings(); }),
        };
        var mh = _h.State.MirrorHealth;
        if (mh.Count > 0) { list2.Add(Ui.Section("Mirror speeds (last seen)")); foreach (var (host, m) in mh.OrderByDescending(x => x.Value.EwmaKBps)) list2.Add(Ui.Note($"{host}   {(m.EwmaKBps > 0 ? $"{m.EwmaKBps / 1024:0.0} MB/s" : "no data")}   failures: {m.ConsecutiveFailures}")); }
        return [.. list2];
    }

    private void ReinstallNext()
    {
        var store = new VersionStore(_h.Paths); var g = _h.State.CurrentVersion;
        if (g is null || !store.IsComplete(g)) { Ui.Info("Nothing installed."); return; }
        if (ProcessProbe.PlayerRunningIn(_h.Paths.Version(g))) { Ui.Info("Close Roblox first."); return; }
        if (!Ui.Confirm("Remove the installed Roblox version? The next launch downloads it again.", "Remove")) return;
        store.Prune(new HashSet<string>(), _ => false); _h.State.InstalledVersions.Clear(); _h.State.CurrentVersion = null; _h.SaveState(); Build();
    }

    private void Register()
    {
        if (!string.Equals(Path.GetFileName(Environment.ProcessPath), "Halex.exe", StringComparison.OrdinalIgnoreCase)) { Ui.Info("Run the published Halex.exe to register (this build runs under a host process)."); return; }
        var reg = _h.Registry; var others = RegistryService.Schemes.Select(reg.Status).Where(x => x.State == HandlerState.Drifted).ToList();
        if (others.Count > 0 && !Ui.Confirm($"Another launcher currently handles Roblox links:\n\n{Shorten(others[0].Command)}\n\nHalex will take over and can restore it later.")) return;
        try { _h.RegisterAll(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { Ui.Info("Couldn't write the registry: " + e.Message); Log.Warning(e, "register failed"); }
        Build(); _leader.NotifyChanged();
    }

    private void Restore()
    {
        var reg = _h.Registry; foreach (var sc in RegistryService.Schemes) reg.Unregister(sc, _h.State.Registry);
        _h.SaveState(); Build(); _leader.NotifyChanged();
    }
}
