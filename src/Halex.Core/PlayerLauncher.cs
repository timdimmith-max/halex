using System.Diagnostics;

namespace Halex.Core;

public static class PlayerLauncher
{
    /// <summary>
    /// Spawns the Player. Exe path comes from the version store only (never config/URI); the single argument is rebuilt
    /// from validated tokens; no shell involved (SECURITY §5.2).
    /// </summary>
    public static Process Launch(Paths paths, string versionGuid, LaunchRequest req)
    {
        var dir = paths.Version(versionGuid);
        var exe = Path.Combine(dir, VersionStore.PlayerExe);
        if (!File.Exists(exe)) throw new HalexException("HLX-LCH-001", "player executable missing");
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = dir };
        psi.ArgumentList.Add(req.ToArgument(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        return Process.Start(psi) ?? throw new HalexException("HLX-LCH-002", "process failed to start");
    }
}

/// <summary>
/// Opt-in multi-instance: hold the client's singleton mutex from OUR process so extra Players can start.
/// No handle to, or memory of, the Player is touched. Unavailable if something else already owns it.
/// </summary>
public sealed class MultiInstanceHold : IDisposable
{
    private Mutex? _m;
    public bool Held { get; }

    public MultiInstanceHold()
    {
        _m = new Mutex(true, "ROBLOX_singletonMutex", out var created);
        Held = created;
        if (!created) { _m.Dispose(); _m = null; }
    }

    public void Dispose() { if (_m is not null) { try { _m.ReleaseMutex(); } catch (ApplicationException) { } _m.Dispose(); _m = null; } }
}
