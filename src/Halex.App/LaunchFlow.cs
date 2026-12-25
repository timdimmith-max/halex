using System.Windows;
using Halex.Core;
using Halex.Integrations;
using Serilog;

namespace Halex.App;

/// <summary>One join request on the windowed path: validate → (dialog if slow) → pipeline → optional log watching (presence/history/tray).</summary>
/// <param name="pipeline">test hook: replaces the real install-and-launch</param>
internal sealed class LaunchFlow(AppHost host, Leader leader, Func<LaunchRequest, ProgressHub, CancellationToken, Task<LaunchOutcome>>? pipeline = null)
{
    public async Task RunAsync(string arg, bool safe, SemaphoreSlim gate)
    {
        LaunchRequest req;
        try { req = LaunchRequest.Parse(arg, host.Settings.Launch.StrictUri); }
        catch (UriException e)
        {
            Log.Warning("Rejected launch link: {E}", e.Message);
            Ui.Info(L.T("Halex refused this Roblox link because it looked malformed or unsafe.") + "\n\n" + e.Message);
            return;
        }

        var s = host.Settings.Launch; var hub = new ProgressHub();
        var cts = new CancellationTokenSource(); // not disposed: the dialog may still raise Cancelled while closing
        LaunchDialog? dlg = null; var finished = false;
        void EnsureDialog(bool forError = false)
        {
            if (dlg is not null || (!forError && (finished || s.ShowDialog == "never"))) return;
            dlg = new LaunchDialog(); dlg.Attach(hub); dlg.Cancelled += cts.Cancel; dlg.Show();
        }
        if (s.ShowDialog == "always") EnsureDialog();
        hub.Updated += _ => { if (hub.NeedsUi) Application.Current.Dispatcher.BeginInvoke(() => EnsureDialog()); }; // a real download is never "instant"
        _ = Task.Delay(Math.Max(0, s.DialogDelayMs)).ContinueWith(_ => EnsureDialog(), TaskScheduler.FromCurrentSynchronizationContext());

        LaunchOutcome? outcome = null; Exception? failure = null; var gated = false;
        try
        {
            await gate.WaitAsync(cts.Token); gated = true;
            var mi = host.Settings.Integrations.MultiInstance;
            if (mi.Enabled && mi.AcknowledgedAt is not null && host.State.Compat?.Off("multiInstance") != true && !leader.EnsureHold().Held)
                host.Notices.Add("Multi-instance didn't start: close every Roblox window first, then launch from Halex.");
            outcome = await Task.Run(() => pipeline?.Invoke(req, hub, cts.Token) ?? LaunchPipeline.RunAsync(host.MakeContext(), req, safe, hub, cts.Token));
        }
        catch (OperationCanceledException) { Log.Information("Launch cancelled by user"); }
        catch (Exception e) { failure = e; Log.Error(e, "Launch failed"); }
        finally { finished = true; if (gated) gate.Release(); }

        if (failure is not null) { EnsureDialog(forError: true); await dlg!.ShowErrorAsync(failure); return; }
        dlg?.Finish();
        if (outcome is null) return;
        foreach (var n in outcome.Notices) Log.Information("notice: {N}", n);
        leader.NotifyChanged();

        var i = host.Settings.Integrations;
        if (i.DiscordRpc.Enabled || i.SessionHistory.Enabled || i.ServerRegionLookup.Enabled || host.Settings.General.TrayWhilePlaying || leader.Hold is { Held: true }) await WatchAsync(outcome, req);
        else outcome.Player.Dispose();
        await outcome.Housekeeping;
    }

    private async Task WatchAsync(LaunchOutcome o, LaunchRequest req)
    {
        leader.BeginWatch(); leader.PlayerStarted(o.Player); leader.TrimIfIdle();
        var i = host.Settings.Integrations; var spawn = DateTime.UtcNow.AddSeconds(-2);
        var tracker = new SessionTracker(); var web = new RobloxWebClient(host.Http); var region = new RegionLookup(host.Http);
        var exited = o.Player.WaitForExitAsync(); string? firstJob = null; var saving = new List<Task>();
        async Task<GameInfo?> Game(long? place) => i.GameInfoLookup.Enabled && place is { } p ? await web.GetGameAsync(p, default) : null;
        async Task<string?> Region(string? ip) => i.ServerRegionLookup.Enabled && ip is not null ? await region.LookupAsync(ip, default) : null;

        var played = new PlayedGames(g => { if (i.SessionHistory.Enabled) saving.Add(SaveAsync(g)); });
        async Task SaveAsync(PlayedGame g)
        {
            try
            {
                var name = (await Game(g.PlaceId))?.Name; var where = await Region(g.ServerIp);
                new SessionHistory(Path.Combine(host.Paths.Config, "sessions.jsonl"), i.SessionHistory.MaxEntries).Append(new(
                    Guid.NewGuid().ToString("N")[..12], g.Start, g.End, g.PlaceId, name, SessionHistory.HashJob(g.JobId), where, (int)(g.End - g.Start).TotalSeconds, g.Exit, o.VersionGuid));
            }
            catch (Exception e) { Log.Warning(e, "session record failed"); }
        }

        tracker.Changed += async s =>
        {
            try
            {
                played.On(s, DateTime.UtcNow);
                if (s.Phase == SessionPhase.Left) { leader.Presence?.Clear(); return; }
                if (s.Phase is not (SessionPhase.InGame or SessionPhase.Joining) || !i.DiscordRpc.Enabled) return;
                firstJob ??= s.JobId;
                var game = await Game(s.PlaceId); var regionText = i.DiscordRpc.ShowServerRegion ? await Region(s.ServerIp) : null;
                if (tracker.State.JobId != s.JobId || tracker.State.Phase == SessionPhase.Left) return; // moved on while we were looking things up
                var secret = tracker.State.Private || (req.IsPrivate && s.JobId == firstJob);
                var hide = secret && i.DiscordRpc.HidePrivateServers;
                var details = hide || !i.DiscordRpc.ShowGameName || game is null ? "Playing Roblox" : $"Playing {game.Name}";
                var join = i.DiscordRpc.ShowJoinButton && !secret && s.PlaceId is { } pl && s.JobId is { } job ? $"https://www.roblox.com/games/start?placeId={pl}&gameInstanceId={job}" : null;
                leader.EnsurePresence()?.Show(details, hide ? null : regionText, s.StartedUtc, hide ? null : game?.IconUrl, join);
            }
            catch (Exception e) { Log.Warning(e, "presence update failed"); }
        };

        try { await new LogWatcher(LogWatcher.DefaultDir).RunAsync(spawn, tracker.Apply, exited, default, leader.ClaimedLogs); await exited; }
        catch (Exception e) { Log.Warning(e, "log watching failed"); }
        finally
        {
            leader.Presence?.Clear();
            // crashes end with an NTSTATUS error (large negative); -1 is "closed from the tray"
            played.Close(DateTime.UtcNow, o.Player.HasExited && o.Player.ExitCode < -1 ? "crash" : "normal");
            await Task.WhenAll(saving);
            o.Player.Dispose();
            leader.EndWatch();
        }
    }
}
