using System.Collections.Concurrent;
using System.Diagnostics;
using System.Windows;
using Halex.Core;
using Serilog;

namespace Halex.App;

/// <summary>Work already in flight when the fast path decides a window is needed after all.</summary>
internal sealed record Handoff(Task<LaunchOutcome> Pipeline, ProgressHub Hub, CancellationTokenSource Cts, IReadOnlyList<PipeMessage> Pending);

/// <summary>
/// "Direct play": a join link with nothing to show runs the whole launch without ever creating WPF/Fluent windows.
/// If real work shows up (a download), the delay passes, or something fails, the running pipeline is handed to the UI instead.
/// </summary>
internal static class FastPath
{
    /// <summary>Only when nothing needs Halex to stay alive or to draw anything after the game starts.</summary>
    public static bool Eligible(AppHost h)
    {
        var s = h.Settings;
        return !s.Integrations.DiscordRpc.Enabled && !s.Integrations.SessionHistory.Enabled && !s.Integrations.ServerRegionLookup.Enabled
            && !s.Integrations.MultiInstance.Enabled && !s.General.TrayWhilePlaying && s.Launch.ShowDialog != "always";
    }

    /// <returns>null when the launch finished cleanly with no window; otherwise the work to continue in the UI.</returns>
    public static Handoff? Run(AppHost host, Coordinator coord, string arg, bool safe)
    {
        LaunchRequest req;
        try { req = LaunchRequest.Parse(arg, host.Settings.Launch.StrictUri); }
        catch (UriException e)
        {
            Log.Warning("Rejected launch link: {E}", e.Message);
            MessageBox.Show(L.T("Halex refused this Roblox link because it looked malformed or unsafe.") + "\n\n" + e.Message, "Halex", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }

        var queue = new ConcurrentQueue<PipeMessage>(); var serverCts = new CancellationTokenSource();
        _ = coord.ServeAsync(m => { queue.Enqueue(m); return Task.CompletedTask; }, serverCts.Token);
        host.RepairHandlers();

        var hub = new ProgressHub(); var cts = new CancellationTokenSource();
        var task = Task.Run(() => LaunchPipeline.RunAsync(host.MakeContext(), req, safe, hub, cts.Token));
        var s = host.Settings.Launch; var sw = Stopwatch.StartNew();

        Handoff Hand()
        {
            serverCts.Cancel();
            return new Handoff(task, hub, cts, Drain(queue));
        }

        while (!task.IsCompleted)
        {
            if (s.ShowDialog != "never" && (sw.ElapsedMilliseconds >= s.DialogDelayMs || hub.NeedsUi)) return Hand();
            Thread.Sleep(8);
        }
        if (!task.IsCompletedSuccessfully) return task.IsCanceled ? Stop(serverCts) : Hand(); // failures need a window to explain themselves
        task.Result.Player.Dispose();
        host.MarkHealthy();

        // The game is up. Finish the chores that used to die with this process, still answering other links meanwhile.
        var updates = new UpdateService(host); using var chores = new CancellationTokenSource();
        var update = updates.Due ? Task.Run(() => updates.CheckAsync(force: false, download: true, background: true, chores.Token)) : Task.CompletedTask;
        var all = Task.WhenAll(task.Result.Housekeeping, update);
        while (!all.IsCompleted && queue.IsEmpty && sw.Elapsed < TimeSpan.FromMinutes(10)) Thread.Sleep(50);
        if (!update.IsCompleted) { chores.Cancel(); try { update.Wait(5000); } catch (AggregateException) { } } // a new link comes first; the next launch retries

        Thread.Sleep(60); // let a link that arrived while we were finishing land in the queue
        serverCts.Cancel();
        var pending = Drain(queue);
        if (pending.Count > 0) return new Handoff(task, hub, cts, pending);
        updates.ApplyOnExit();
        return null;
    }

    private static Handoff? Stop(CancellationTokenSource server) { server.Cancel(); return null; }
    private static List<PipeMessage> Drain(ConcurrentQueue<PipeMessage> q) { var l = new List<PipeMessage>(); while (q.TryDequeue(out var m)) l.Add(m); return l; }
}
