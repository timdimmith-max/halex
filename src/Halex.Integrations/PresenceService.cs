using DiscordRPC;

namespace Halex.Integrations;

public interface IPresenceService : IDisposable
{
    void Show(string details, string? state, DateTime startUtc, string? iconUrl, string? joinUrl);
    void Clear();
}

/// <summary>Discord Rich Presence over the local IPC pipe. Silent when Discord isn't running. Disabled until a Discord application id is configured.</summary>
public sealed class PresenceService : IPresenceService
{
    private DiscordRpcClient? _c;

    public static bool Available(string appId) => !string.IsNullOrWhiteSpace(appId);

    public PresenceService(string appId)
    {
        if (!Available(appId)) return;
        _c = new DiscordRpcClient(appId) { SkipIdenticalPresence = true };
        _c.Initialize();
    }

    public void Show(string details, string? state, DateTime startUtc, string? iconUrl, string? joinUrl)
    {
        if (_c is null) return;
        var p = new RichPresence
        {
            Details = Trunc(details), State = state is null ? null : Trunc(state),
            Timestamps = new Timestamps(startUtc),
            Assets = iconUrl is null ? null : new Assets { LargeImageKey = iconUrl },
        };
        if (joinUrl is not null) p.Buttons = [new Button { Label = "Join", Url = joinUrl }];
        _c.SetPresence(p);
    }

    public void Clear() => _c?.ClearPresence();
    public void Dispose() { _c?.ClearPresence(); _c?.Dispose(); _c = null; }
    private static string Trunc(string s) => s.Length <= 120 ? s : s[..120];
}
