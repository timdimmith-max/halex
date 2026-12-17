using System.Windows;
using Halex.Core;
using Halex.Integrations;
using Serilog;

namespace Halex.App;

/// <summary>One join request on the windowed path: validate → (dialog if slow) → pipeline → optional log watching (presence/history/tray).</summary>
internal sealed class LaunchFlow(AppHost host, Leader leader)
{
    public async Task RunAsync(string arg, bool safe, SemaphoreSlim gate)
    {
        LaunchRequest req;
        try { req = LaunchRequest.Parse(arg); }
        catch (UriException e)
        {
            Log.Warning("Rejected launch link: {E}", e.Message);
            Ui.Info("Halex refused this Roblox link because it looked malformed or unsafe.\n\n" + e.Message);
            return;
        }

        var s = host.Settings.Launch; var hub = new ProgressHub();
        using var cts = new CancellationTokenSource();
        LaunchDialog? dlg = null;
        void EnsureDialog()
        {
            if (dlg is not null || s.ShowDialog == "never") return;
            dlg = new LaunchDialog(); dlg.Attach(hub); dlg.Cancelled += cts.Cancel; dlg.Show();
        }
        if (s.ShowDialog == "always") EnsureDialog();
        hub.Updated += _ => { if (hub.NeedsUi) Application.Current.Dispatcher.BeginInvoke(EnsureDialog); }; // a real download is never "instant"
        _ = Task.Delay(s.DialogDelayMs).ContinueWith(_ => EnsureDialog(), TaskScheduler.FromCurrentSynchronizationContext());

        LaunchOutcome? outcome = null; Exception? failure = null;
        await gate.WaitAsync();
        try
        {
            var mi = host.Settings.Integrations.MultiInstance;
            if (mi.Enabled && mi.AcknowledgedAt is not null && host.State.Compat?.Off("multiInstance") != true && !leader.EnsureHold()!.Held)
                host.Notices.Add("Multi-instance unavailable: Roblox's singleton mutex is already owned by another process.");
            outcome = await Task.Run(() => LaunchPipeline.RunAsync(host.MakeContext(), req, safe, hub, cts.Token));
        }
        catch (OperationCanceledException) { Log.Information("Launch cancelled by user"); }
        catch (Exception e) { failure = e; Log.Error(e, "Launch failed"); }
        finally { gate.Release(); }

        if (failure is not null) { EnsureDialog(); if (dlg is not null) await dlg.ShowErrorAsync(failure); return; }
        dlg?.Close();
        if (outcome is null) return;
        foreach (var n in outcome.Notices) Log.Information("notice: {N}", n);

        var i = host.Settings.Integrations;
        if (i.DiscordRpc.Enabled || i.SessionHistory.Enabled || i.ServerRegionLookup.Enabled || host.Settings.General.TrayWhilePlaying) await WatchAsync(outcome, req);
        else outcome.Player.Dispose();
    }

    private async Task WatchAsync(LaunchOutcome o, LaunchRequest req)
    {
        leader.BeginWatch(); leader.PlayerStarted(o.Player); leader.TrimIfIdle();
        var i = host.Settings.Integrations; var spawn = DateTime.UtcNow.AddSeconds(-2);
        var tracker = new SessionTracker(); var web = new RobloxWebClient(host.Http); var region = new RegionLookup(host.Http);
        GameInfo? game = null; string? regionText = null; var start = DateTime.UtcNow; long? place = req.PlaceId; string? job = null;
        var exited = o.Player.WaitForExitAsync();

        tracker.Changed += async s =>
        {
            try
            {
                place = s.PlaceId ?? place; job = s.JobId ?? job;
                if (s.Phase == SessionPhase.Left) { leader.Presence?.Clear(); return; }
                if (s.Phase != SessionPhase.InGame && s.Phase != SessionPhase.Joining) return;
                start = s.StartedUtc;
                if (i.GameInfoLookup.Enabled && s.PlaceId is { } p) game = await web.GetGameAsync(p, default);
                if (i.ServerRegionLookup.Enabled && s.ServerIp is { } ip) regionText = await region.LookupAsync(ip, default);
                if (!i.DiscordRpc.Enabled) return;
                var hide = req.IsPrivate && i.DiscordRpc.HidePrivateServers;
                var details = hide || !i.DiscordRpc.ShowGameName ? "Playing Roblox" : game is null ? "Playing Roblox" : $"Playing {game.Name}";
                var state = i.DiscordRpc.ShowServerRegion && !hide ? regionText : null;
                var join = i.DiscordRpc.ShowJoinButton && !hide && place is { } pl && job is not null ? $"https://www.roblox.com/games/start?placeId={pl}&gameInstanceId={job}" : null;
                leader.EnsurePresence()?.Show(details, state, start, hide ? null : game?.IconUrl, join);
            }
            catch (Exception e) { Log.Warning(e, "presence update failed"); }
        };

        try { await new LogWatcher(LogWatcher.DefaultDir).RunAsync(spawn, tracker.Apply, exited, default); await exited; }
        catch (Exception e) { Log.Warning(e, "log watching failed"); }
        finally
        {
            try
            {
                leader.Presence?.Clear();
                if (i.SessionHistory.Enabled)
                {
                    var end = DateTime.UtcNow;
                    new SessionHistory(Path.Combine(host.Paths.Config, "sessions.jsonl"), i.SessionHistory.MaxEntries).Append(new(
                        Guid.NewGuid().ToString("N")[..12], start, end, place, game?.Name, SessionHistory.HashJob(job),
                        regionText, (int)(end - start).TotalSeconds, o.Player.HasExited && o.Player.ExitCode == 0 ? "normal" : "crash", o.VersionGuid));
                }
            }
            catch (Exception e) { Log.Warning(e, "session record failed"); }
            o.Player.Dispose();
            leader.EndWatch();
        }
    }
}
