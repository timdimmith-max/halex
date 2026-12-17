using System.Net.Http;
using Halex.Core;
using Serilog;

namespace Halex.App;

internal enum UpdateState { NotConfigured, Idle, Checking, UpToDate, Available, Downloading, Ready, Failed }

/// <summary>Self-update from GitHub Releases (verified download), shared by the home screen, the Halex page and the tray.</summary>
internal sealed class UpdateService(AppHost host)
{
    public UpdateState State { get; private set; } = Release.Configured ? UpdateState.Idle : UpdateState.NotConfigured;
    public ReleaseInfo? Latest { get; private set; }
    public string? Error { get; private set; }
    private string? _verified;
    public event Action? Changed;

    public static Version Current => System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version is { } v ? new(v.Major, v.Minor, Math.Max(0, v.Build)) : new(0, 0, 0);

    private void Set(UpdateState s, string? error = null) { State = s; Error = error; Changed?.Invoke(); }

    private static string TargetExe(AppHost h) => File.Exists(SelfInstall.TargetExe(h.Paths)) ? SelfInstall.TargetExe(h.Paths) : Environment.ProcessPath!;

    /// <param name="force">user pressed "Check now": ignore the interval and the on/off setting</param>
    public async Task CheckAsync(bool force, bool download = false)
    {
        if (!Release.Configured) { Set(UpdateState.NotConfigured); return; }
        if (State is UpdateState.Checking or UpdateState.Downloading) return;
        var s = host.Settings.Updates; var st = host.State.SelfUpdate;
        if (!force && (!s.Enabled || (DateTime.TryParse(st.LastCheckAt, null, System.Globalization.DateTimeStyles.RoundtripKind, out var last) && DateTime.UtcNow - last < TimeSpan.FromHours(6)))) return;
        Set(UpdateState.Checking);
        try
        {
            var u = new SelfUpdater(host.Http, Release.Repo, Release.PublicKeyB64);
            var rel = await u.CheckAsync(Current, s.Channel == "prerelease", default);
            st.LastCheckAt = DateTime.UtcNow.ToString("o");
            await RefreshCompatAsync(u);
            host.SaveState();
            if (rel is null || rel.Tag == s.SkipVersion && !force) { Latest = null; Set(UpdateState.UpToDate); return; }
            Latest = rel; Set(UpdateState.Available);
            if (download) await DownloadAsync();
        }
        catch (Exception e) when (e is HttpRequestException or HalexException or TaskCanceledException or System.Text.Json.JsonException or IOException)
        { Log.Warning(e, "update check failed"); Set(UpdateState.Failed, "Couldn't reach GitHub. Try again later."); }
    }

    /// <summary>Signed kill switch: features the maintainers turned off (e.g. after a Roblox policy change). Can only disable, never enable.</summary>
    private async Task RefreshCompatAsync(SelfUpdater u)
    {
        try
        {
            var c = await u.FetchCompatAsync(default);
            host.State.Compat = c is null || c.Disable.Length == 0 && string.IsNullOrEmpty(c.Message) ? null
                : new() { Disable = [.. c.Disable], Message = c.Message, CheckedAt = DateTime.UtcNow.ToString("o") };
            Changed?.Invoke();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or HalexException) { Log.Warning(e, "compat check failed"); } // keep the last verified notice
    }

    private void MarkSwapPending() { host.State.SelfUpdate.PendingFrom = Current.ToString(); host.State.SelfUpdate.StartAttempts = 0; host.SaveState(); }

    public async Task DownloadAsync()
    {
        if (Latest is null || State == UpdateState.Downloading) return;
        Set(UpdateState.Downloading);
        try
        {
            _verified = await new SelfUpdater(host.Http, Release.Repo, Release.PublicKeyB64).DownloadVerifiedAsync(Latest, Path.Combine(host.Paths.Temp, "update"), default);
            host.State.SelfUpdate.LastGood = Current.ToString(); host.SaveState();
            Set(UpdateState.Ready);
        }
        catch (Exception e) when (e is HttpRequestException or HalexException or TaskCanceledException or IOException)
        { Log.Warning(e, "update download/verify failed"); _verified = null; Set(UpdateState.Failed, e is HalexException h ? $"Update rejected: {h.Message}" : "Download failed. Try again later."); }
    }

    /// <summary>Swap in the verified build and start it. Caller must then shut this process down.</summary>
    public bool ApplyAndRestart()
    {
        if (State != UpdateState.Ready || _verified is null) return false;
        try { MarkSwapPending(); SelfUpdater.SwapAndRestart(_verified, TargetExe(host)); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warning(e, "update swap failed"); Set(UpdateState.Failed, "Couldn't replace Halex.exe: " + e.Message); return false; }
    }

    /// <summary>Quietly put the new build in place for the next start (no restart). Used when Halex is about to exit anyway.</summary>
    public void ApplyOnExit()
    {
        if (State != UpdateState.Ready || _verified is null || !host.Settings.Updates.Enabled) return;
        try { MarkSwapPending(); SelfUpdater.Swap(_verified, TargetExe(host)); Log.Information("Update {V} staged for next start", Latest?.Version); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warning(e, "silent update failed"); }
    }

    public void SkipThisVersion() { if (Latest is { } l) { host.Settings.Updates.SkipVersion = l.Tag; host.SaveSettings(); Latest = null; Set(UpdateState.UpToDate); } }
}
