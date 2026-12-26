using System.Net.Http;
using Halex.Core;
using Serilog;

namespace Halex.App;

internal enum UpdateState { NotConfigured, Idle, Checking, UpToDate, Available, Downloading, Ready, Failed }

/// <summary>Self-update from GitHub Releases (verified download), shared by the home screen, the Halex page, the tray and the no-window path.</summary>
/// <param name="updater">test hook</param>
/// <param name="exe">test hook: the file an update replaces</param>
internal sealed class UpdateService(AppHost host, Func<SelfUpdater>? updater = null, string? exe = null)
{
    /// <summary>Speed cap while a game may be starting or running, so updating never competes with joining.</summary>
    public const long BackgroundBytesPerSecond = 3L << 20;

    public UpdateState State { get; private set; } = Release.Configured ? UpdateState.Idle : UpdateState.NotConfigured;
    public ReleaseInfo? Latest { get; private set; }
    public string? Error { get; private set; }
    /// <summary>0–1 while downloading.</summary>
    public double Progress { get; private set; }
    private string? _verified;
    public event Action? Changed;

    public static Version Current => typeof(UpdateService).Assembly.GetName().Version is { } v ? new(v.Major, v.Minor, Math.Max(0, v.Build)) : new(0, 0, 0);

    public bool Busy => State is UpdateState.Checking or UpdateState.Downloading;

    /// <summary>Automatic checks: at most every 6 hours, counted from the last one that finished (an interrupted download is retried next time).</summary>
    public bool Due => Release.Configured && host.Settings.Updates.Enabled
        && !(DateTime.TryParse(host.State.SelfUpdate.LastCheckAt, null, System.Globalization.DateTimeStyles.RoundtripKind, out var last) && DateTime.UtcNow - last < TimeSpan.FromHours(6));

    private void Set(UpdateState s, string? error = null) { State = s; Error = error; Changed?.Invoke(); }
    private SelfUpdater NewUpdater() => updater?.Invoke() ?? host.Updater;
    private void Checked() { host.State.SelfUpdate.LastCheckAt = DateTime.UtcNow.ToString("o"); host.SaveState(); }

    private string TargetExe() => exe ?? (File.Exists(SelfInstall.TargetExe(host.Paths)) ? SelfInstall.TargetExe(host.Paths) : Environment.ProcessPath!);

    /// <param name="force">user pressed "Check now": ignore the interval, the on/off setting and skipped versions</param>
    /// <param name="background">a game may be starting: limit the download speed</param>
    public async Task CheckAsync(bool force, bool download = false, bool background = false, CancellationToken ct = default)
    {
        if (!Release.Configured) { Set(UpdateState.NotConfigured); return; }
        if (Busy || State == UpdateState.Ready || (!force && !Due)) return;
        Set(UpdateState.Checking);
        try
        {
            var u = NewUpdater();
            var rel = await u.CheckAsync(Current, host.Settings.Updates.Channel == "prerelease", ct);
            await host.RefreshCompatAsync(ct, u);
            var skip = rel is not null && !force && (rel.Tag == host.Settings.Updates.SkipVersion || rel.Version.ToString() == host.State.SelfUpdate.RolledBack);
            Log.Information("Update check: running {Mine}, latest {Theirs}{Skip}", Current, rel?.Tag ?? "same", skip ? " (skipped)" : "");
            if (rel is null || skip) { Latest = null; Checked(); Set(UpdateState.UpToDate); return; }
            Latest = rel; Set(UpdateState.Available);
            if (download) await DownloadAsync(background, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { Set(UpdateState.Idle); }
        catch (Exception e) when (e is HttpRequestException or HalexException or TaskCanceledException or System.Text.Json.JsonException or IOException)
        { Log.Warning(e, "update check failed"); Set(UpdateState.Failed, e is HalexException h ? h.Message : L.T("Couldn't reach GitHub. Try again later.")); }
    }

    public async Task DownloadAsync(bool background = false, CancellationToken ct = default)
    {
        if (Latest is null || State == UpdateState.Downloading) return;
        Progress = 0; Set(UpdateState.Downloading);
        try
        {
            var user = host.Settings.Download.BandwidthLimitKBps * 1024L;
            var cap = background ? (user > 0 ? Math.Min(user, BackgroundBytesPerSecond) : BackgroundBytesPerSecond) : user;
            _verified = await NewUpdater().DownloadVerifiedAsync(Latest, Path.Combine(host.Paths.Temp, "update"), ct,
                new Direct(p => { Progress = p; Changed?.Invoke(); }), cap > 0 ? new RateLimiter(cap) : null);
            host.State.SelfUpdate.LastGood = Current.ToString(); Checked();
            Log.Information("Update {V} downloaded and verified", Latest.Version);
            Set(UpdateState.Ready);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { Set(UpdateState.Available); }
        catch (Exception e) when (e is HttpRequestException or HalexException or TaskCanceledException or IOException)
        { Log.Warning(e, "update download/verify failed"); _verified = null; Set(UpdateState.Failed, e is HalexException h ? $"Update rejected: {h.Message}" : L.T("Download failed. Try again later.")); }
    }

    private sealed class Direct(Action<double> on) : IProgress<double> { public void Report(double v) => on(v); }

    /// <summary>Swap in the verified build and start it. Caller must then shut this process down.</summary>
    public bool ApplyAndRestart() => Swap(target => SelfUpdater.SwapAndRestart(_verified!, target));

    /// <summary>Quietly put the new build in place for the next start (no restart). Used when Halex is about to exit anyway.</summary>
    public bool ApplyOnExit() => host.Settings.Updates.Enabled && Swap(target =>
    {
        SelfUpdater.Swap(_verified!, target);
        Log.Information("Update {V} installed for next start", Latest?.Version);
        try { File.Delete(_verified!); } catch (IOException) { }
    });

    private bool Swap(Action<string> swap)
    {
        if (State != UpdateState.Ready || _verified is null) return false;
        var su = host.State.SelfUpdate;
        su.PendingFrom = Current.ToString(); su.StartAttempts = 0; host.SaveState(); // before the swap: the new build must find it
        try { swap(TargetExe()); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            su.PendingFrom = null; host.SaveState(); // still the old build: nothing to prove or roll back
            Log.Warning(e, "update swap failed"); Set(UpdateState.Failed, L.T("Couldn't replace Halex.exe: ") + e.Message); return false;
        }
    }

    public void SkipThisVersion() { if (Latest is { } l) { host.Settings.Updates.SkipVersion = l.Tag; host.SaveSettings(); Latest = null; Checked(); Set(UpdateState.UpToDate); } }
}
