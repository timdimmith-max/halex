using System.Diagnostics;
using System.Windows;
using Halex.Core;
using Halex.Integrations;
using Serilog;

namespace Halex.App;

/// <summary>The one live Halex process: serves the pipe, runs launches, owns windows/tray/updates, and decides when to exit.</summary>
internal sealed class Leader(AppHost host, App app, Coordinator coord)
{
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _gate = new(1, 1); // one install/launch pipeline at a time; the cross-process file lock covers other Halex instances
    private readonly List<Process> _players = [];
    private int _active, _watching;
    private DateTime _lastManualLaunch;
    private bool _quitting, _homeWaits; // _homeWaits: home is hidden behind settings and comes back when settings closes
    private HomeWindow? _home;
    private SettingsWindow? _settings;
    private TrayService? _tray;

    public UpdateService Updates { get; } = new(host);
    public MultiInstanceHold? Hold { get; private set; }
    public IPresenceService? Presence { get; private set; }
    /// <summary>Roblox logs already followed by a running watcher, so two games never share one.</summary>
    public HashSet<string> ClaimedLogs { get; } = new(StringComparer.OrdinalIgnoreCase);
    public event Action? StateChanged;

    public void NotifyChanged() => StateChanged?.Invoke();

    /// <summary>With "close to tray" on, closing the home window hides it instead of quitting.</summary>
    public bool HideInsteadOfClose => !_quitting && host.Settings.General.CloseToTray;

    public void Start(string[] args, Handoff? handoff)
    {
        Appearance.Apply(host.Settings.General); L.Load(host.Settings.General.Language);
        Updates.Changed += () => { if (!Updates.Busy) app.Dispatcher.InvokeAsync(ExitIfIdle); }; // we may have stayed open only to finish it
        _ = coord.ServeAsync(m => app.Dispatcher.InvokeAsync(() => Handle(m)).Task, _cts.Token);
        host.RepairHandlers(); // spec: repair on next Halex start, no resident watcher

        var launch = args.FirstOrDefault(a => a.StartsWith("roblox-player:", StringComparison.OrdinalIgnoreCase) || a.StartsWith("roblox://", StringComparison.OrdinalIgnoreCase));
        if (handoff is not null) _ = AdoptAsync(handoff);
        else if (launch is not null) _ = RunLaunch(launch, args.Contains("--safe"));
        else if (args.Contains("--splash-demo")) new LaunchDialog().Show();
        else ShowHome();

        _ = Updates.CheckAsync(force: false, download: true, background: launch is not null);
        _ = Task.Delay(TimeSpan.FromSeconds(15)).ContinueWith(_ => { if (!_exiting) host.MarkHealthy(); }); // survived start-up: an update is proven good
    }

    // ---------------- messages & windows ----------------
    private async Task Handle(PipeMessage m)
    {
        switch (m.Cmd)
        {
            case PipeCmd.Launch: await RunLaunch(m.Arg!, false); break;
            case PipeCmd.ShowUi: ShowHome(); break;
            case PipeCmd.RepairHandlers: host.RepairHandlers(); NotifyChanged(); break;
        }
    }

    public void ShowHome()
    {
        var open = _settings; _settings = null; _homeWaits = false; // only one of the two is ever visible
        if (_home is null)
        {
            _home = new HomeWindow(host, this);
            _home.Closed += (_, _) => { _home = null; RefreshTray(); ExitIfIdle(); TrimIfIdle(); };
            _home.Show();
            if (host.State.FirstRunCompletedAt is null) app.Dispatcher.InvokeAsync(() => { if (_home is not null) new WelcomeWindow(host, this) { Owner = _home }.ShowDialog(); });
        }
        else { if (!_home.IsVisible) _home.Show(); if (_home.WindowState == WindowState.Minimized) _home.WindowState = WindowState.Normal; _home.Activate(); }
        open?.Close(); // after home is up: with no window at all Halex would exit
        RefreshTray();
    }

    public void ShowSettings(string? page = null)
    {
        if (_settings is null)
        {
            var w = _settings = new SettingsWindow(host, this, page);
            w.Closed += (_, _) => { if (_settings == w) { _settings = null; if (_homeWaits && !_quitting) ShowHome(); } ExitIfIdle(); TrimIfIdle(); };
            if (_home is { IsVisible: true }) { _homeWaits = true; w.PlaceOver(_home); }
            w.Show();
            if (_homeWaits) { _home?.Hide(); w.Activate(); }
        }
        else { if (page is not null) _settings.Go(page); if (_settings.WindowState == WindowState.Minimized) _settings.WindowState = WindowState.Normal; _settings.Activate(); }
    }

    /// <summary>Rebuild open windows after the language changed.</summary>
    public void Reopen(string page)
    {
        var s = _settings; _settings = null; ShowSettings(page); if (s is not null) { _settings!.PlaceOver(s); s.Close(); }
        _home?.Localize(); NotifyChanged();
    }

    // ---------------- launching ----------------
    /// <summary>Launch button and tray. Ignores a second click while the first is still starting (a double-click used to open two games).</summary>
    public Task LaunchRoblox(bool safe = false)
    {
        if (_gate.CurrentCount == 0 || DateTime.UtcNow - _lastManualLaunch < TimeSpan.FromSeconds(4)) return Task.CompletedTask;
        _lastManualLaunch = DateTime.UtcNow;
        return RunLaunch(AppLink(), safe);
    }

    private static string AppLink() => $"roblox-player:1+launchmode:app+launchtime:{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}+robloxLocale:en_us+gameLocale:en_us";

    public async Task RunLaunch(string arg, bool safe)
    {
        Interlocked.Increment(ref _active);
        try { await new LaunchFlow(host, this).RunAsync(arg, safe, _gate); }
        catch (Exception e) { Log.Error(e, "launch flow crashed"); }
        finally { Interlocked.Decrement(ref _active); ExitIfIdle(); }
    }

    /// <summary>Continue a launch the no-window fast path started: show the dialog, report the result, then run anything queued meanwhile.</summary>
    private async Task AdoptAsync(Handoff h)
    {
        Interlocked.Increment(ref _active);
        LaunchDialog? dlg = null;
        try
        {
            if (!h.Pipeline.IsCompleted) { dlg = new LaunchDialog(); dlg.Attach(h.Hub); dlg.Cancelled += h.Cts.Cancel; dlg.Show(); }
            Task chores = Task.CompletedTask;
            try { var o = await h.Pipeline; chores = o.Housekeeping; o.Player.Dispose(); }
            catch (OperationCanceledException) { Log.Information("Launch cancelled by user"); }
            catch (Exception e)
            {
                Log.Error(e, "Launch failed");
                dlg ??= new LaunchDialog(); if (!dlg.IsVisible) dlg.Show();
                await dlg.ShowErrorAsync(e);
            }
            dlg?.Finish();
            foreach (var m in h.Pending) await Handle(m);
            await chores;
        }
        catch (Exception e) { Log.Error(e, "handoff failed"); }
        finally { Interlocked.Decrement(ref _active); ExitIfIdle(); }
    }

    // ---------------- sessions & tray ----------------
    public void PlayerStarted(Process p)
    {
        _players.Add(p); RefreshTray();
        p.EnableRaisingEvents = true; p.Exited += (_, _) => app.Dispatcher.InvokeAsync(() => { _players.Remove(p); RefreshTray(); });
    }

    public void CloseRoblox() { foreach (var p in _players.ToList()) { try { if (!p.HasExited) p.Kill(); } catch (InvalidOperationException) { } } }

    public void RefreshTray()
    {
        var g = host.Settings.General;
        var hidden = _home is { IsVisible: false } && !_homeWaits && g.CloseToTray;
        var playing = _players.Count > 0 && g.TrayWhilePlaying;
        if (!_quitting && (hidden || playing)) { _tray ??= new TrayService(this); _tray.SetPlaying(_players.Count > 0); }
        else { _tray?.Dispose(); _tray = null; ExitIfIdle(); }
    }

    public void BeginWatch() => _watching++;
    public void EndWatch() { if (--_watching == 0) { Hold?.Dispose(); Hold = null; Presence?.Dispose(); Presence = null; ClaimedLogs.Clear(); } }

    /// <summary>Tries again if an earlier attempt failed because Roblox was already open.</summary>
    public MultiInstanceHold EnsureHold() => Hold is { Held: true } h ? h : Hold = new MultiInstanceHold();
    public IPresenceService? EnsurePresence() => Presence ??= PresenceService.Available(AppHost.DiscordAppId) ? new PresenceService(AppHost.DiscordAppId) : null;

    /// <summary>Hand memory back to Windows while Halex only waits on a game (no window open).</summary>
    public void TrimIfIdle()
    {
        if (_home is not null || _settings is not null || !host.Settings.Versions.TrimMemoryWhileIdle || Volatile.Read(ref _active) == 0) return;
        _ = Task.Run(async () => { await Task.Delay(1500); if (_home is null && _settings is null) MemoryTrim.Trim(); });
    }

    // ---------------- exit & update ----------------
    /// <summary>Closes Halex only. A running game keeps running.</summary>
    public void Quit() { _quitting = true; _home?.Close(); _settings?.Close(); _tray?.Dispose(); _tray = null; ExitNow(); }

    public void RestartForUpdate()
    {
        if (!Updates.ApplyAndRestart()) return;
        _quitting = true; _tray?.Dispose(); _tray = null; ExitNow(applyUpdate: false);
    }

    private void ExitIfIdle()
    {
        if (_home is null && _settings is null && _tray is null && Volatile.Read(ref _active) == 0 && !Updates.Busy) ExitNow();
    }

    private bool _exiting;
    private void ExitNow(bool applyUpdate = true)
    {
        if (_exiting) return; _exiting = true;
        if (applyUpdate) { host.MarkHealthy(); Updates.ApplyOnExit(); } // a clean exit proves this build; then put a verified update in place for the next start
        _cts.Cancel(); coord.Dispose(); Log.CloseAndFlush();
        app.Dispatcher.BeginInvoke(new Action(() => app.Shutdown()));
    }
}
