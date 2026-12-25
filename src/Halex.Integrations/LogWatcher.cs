using System.Text;
using System.Text.RegularExpressions;

namespace Halex.Integrations;

public enum LogEventKind { JoinStart, ServerAddress, Connected, Left, PrivateServer }
public sealed record LogEvent(LogEventKind Kind, string? JobId = null, long? PlaceId = null, string? Ip = null, int? Port = null);

/// <summary>Patterns verified against real Player logs 2026-12-17. Formats can change: failures degrade silently (no events).</summary>
public static partial class LogPatterns
{
    [GeneratedRegex(@"\[FLog::Output\] ! Joining game '(?<job>[0-9a-fA-F-]{36})' place (?<place>\d+) at (?<ip>\d{1,3}(?:\.\d{1,3}){3})")] private static partial Regex Join();
    [GeneratedRegex(@"\[FLog::Network\] UDMUX Address = (?<ip>\d{1,3}(?:\.\d{1,3}){3}), Port = (?<port>\d+)")] private static partial Regex Udmux();
    [GeneratedRegex(@"Connection accepted from (?<ip>\d{1,3}(?:\.\d{1,3}){3})\|(?<port>\d+)")] private static partial Regex Accepted();
    [GeneratedRegex(@"\[FLog::SingleSurfaceApp\] leaveUGCGameInternal")] private static partial Regex Leave();
    /// <summary>Joining a private or reserved server, including from inside the Roblox app where Halex never sees the link.</summary>
    [GeneratedRegex(@"GameJoinUtil::(?:joinGamePostPrivateServer|initiateTeleportToReservedServer)|RequestPrivateGame|(?:accessCode|linkCode)(?:=|%3D)[A-Za-z0-9-]{6,}", RegexOptions.IgnoreCase)] private static partial Regex PrivateJoin();
    [GeneratedRegex(@"^\d+\.\d+\.\d+\.\d+_(?<ts>\d{8}T\d{6}Z)_Player_(?<id>[0-9A-Fa-f]{5})_last\.log$")] public static partial Regex FileName();

    public static LogEvent? Parse(string line)
    {
        if (line.Length > 4096) return null;
        if (Join().Match(line) is { Success: true } m) return new(LogEventKind.JoinStart, m.Groups["job"].Value, long.Parse(m.Groups["place"].Value), m.Groups["ip"].Value);
        if (Udmux().Match(line) is { Success: true } u) return new(LogEventKind.ServerAddress, Ip: u.Groups["ip"].Value, Port: int.Parse(u.Groups["port"].Value));
        if (Accepted().Match(line) is { Success: true } a) return new(LogEventKind.Connected, Ip: a.Groups["ip"].Value, Port: int.Parse(a.Groups["port"].Value));
        if (Leave().IsMatch(line)) return new(LogEventKind.Left);
        if (PrivateJoin().IsMatch(line)) return new(LogEventKind.PrivateServer);
        return null;
    }
}

public enum SessionPhase { Idle, Joining, InGame, Left }
public sealed record SessionInfo(SessionPhase Phase, long? PlaceId, string? JobId, string? ServerIp, DateTime StartedUtc, bool Private = false);

/// <summary>Idle → Joining → InGame → (Joining again on teleport) → Left.</summary>
public sealed class SessionTracker
{
    public SessionInfo State { get; private set; } = new(SessionPhase.Idle, null, null, null, DateTime.UtcNow);
    public event Action<SessionInfo>? Changed;
    private bool _nextIsPrivate; // the marker can come before or after the "Joining game" line

    public void Apply(LogEvent e)
    {
        var s = State;
        switch (e.Kind)
        {
            case LogEventKind.JoinStart: State = new(SessionPhase.Joining, e.PlaceId, e.JobId, e.Ip, DateTime.UtcNow, _nextIsPrivate); _nextIsPrivate = false; break;
            case LogEventKind.PrivateServer when s.Phase == SessionPhase.Joining: State = s with { Private = true }; break;
            case LogEventKind.PrivateServer: _nextIsPrivate = true; return;
            case LogEventKind.ServerAddress when s.Phase == SessionPhase.Joining: State = s with { ServerIp = e.Ip ?? s.ServerIp }; break;
            case LogEventKind.Connected when s.Phase == SessionPhase.Joining: State = s with { Phase = SessionPhase.InGame, ServerIp = e.Ip ?? s.ServerIp }; break;
            case LogEventKind.Left: State = s with { Phase = SessionPhase.Left }; break;
            default: return;
        }
        Changed?.Invoke(State);
    }
}

public sealed record PlayedGame(long? PlaceId, string? JobId, string? ServerIp, DateTime Start, DateTime End, string Exit);

/// <summary>Turns session changes into one entry per game actually played: time in menus and loading screens isn't counted.</summary>
public sealed class PlayedGames(Action<PlayedGame> finished)
{
    private SessionInfo? _open; private DateTime _start;

    public void On(SessionInfo s, DateTime now)
    {
        if (s.Phase == SessionPhase.InGame) { if (_open is null || _open.JobId != s.JobId) { Close(now); _open = s; _start = now; } }
        else Close(now);
    }

    public void Close(DateTime now, string exit = "normal")
    {
        if (_open is not { } o) return;
        _open = null; finished(new(o.PlaceId, o.JobId, o.ServerIp, _start, now, exit));
    }
}

/// <summary>Read-only tail of the newest Player log created after launch. Opened with full sharing so Roblox is never blocked.</summary>
public sealed class LogWatcher(string logDir)
{
    public static string DefaultDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "logs");

    /// <summary>Newest Player log (CrashHandler siblings excluded) whose embedded UTC stamp is ≥ spawn − 5 s and not already claimed.</summary>
    public string? Discover(DateTime spawnUtc, ISet<string>? claimed = null)
    {
        if (!Directory.Exists(logDir)) return null;
        string? best = null; DateTime bestTs = default;
        foreach (var f in Directory.EnumerateFiles(logDir, "*_Player_*_last.log"))
        {
            var m = LogPatterns.FileName().Match(Path.GetFileName(f));
            if (!m.Success || claimed?.Contains(f) == true) continue;
            if (!DateTime.TryParseExact(m.Groups["ts"].Value, "yyyyMMdd'T'HHmmss'Z'", null, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var ts)) continue;
            if (ts >= spawnUtc.AddSeconds(-5) && ts >= bestTs) (best, bestTs) = (f, ts);
        }
        return best;
    }

    public async Task RunAsync(DateTime spawnUtc, Action<LogEvent> onEvent, Task playerExited, CancellationToken ct, ISet<string>? claimed = null, TimeSpan? findTimeout = null)
    {
        var deadline = DateTime.UtcNow + (findTimeout ?? TimeSpan.FromSeconds(30));
        string? file = null;
        while (file is null && DateTime.UtcNow < deadline && !ct.IsCancellationRequested) { file = Discover(spawnUtc, claimed); if (file is null) await Task.Delay(250, ct); }
        if (file is null) return; // integrations stay idle; caller shows "log not found"
        claimed?.Add(file);

        long offset = 0; var partial = new StringBuilder();
        while (!ct.IsCancellationRequested)
        {
            var exited = playerExited.IsCompleted;
            ReadNew(file, ref offset, partial, onEvent);
            if (exited) return; // one final drain after exit, then stop
            await Task.WhenAny(Task.Delay(250, ct), playerExited);
        }
    }

    public static void ReadNew(string file, ref long offset, StringBuilder partial, Action<LogEvent> onEvent)
    {
        try
        {
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (offset > fs.Length) { offset = 0; partial.Clear(); } // truncated/recreated
            fs.Seek(offset, SeekOrigin.Begin);
            var buf = new byte[Math.Min(fs.Length - offset, 1 << 20)];
            var n = fs.Read(buf, 0, buf.Length);
            offset += n;
            partial.Append(Encoding.UTF8.GetString(buf, 0, n));
            var text = partial.ToString(); var nl = text.LastIndexOf('\n');
            if (nl < 0) { if (partial.Length > 1 << 20) partial.Clear(); return; }
            partial.Clear().Append(text, nl + 1, text.Length - nl - 1);
            foreach (var line in text[..nl].Split('\n')) if (LogPatterns.Parse(line.TrimEnd('\r')) is { } ev) onEvent(ev);
        }
        catch (IOException) { } // transient; next poll retries
    }
}
