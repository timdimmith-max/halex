using Halex.Config;
using Microsoft.Win32;

namespace Halex.Core;

public enum HandlerState { Missing, Registered, Drifted }
public sealed record HandlerStatus(string Scheme, HandlerState State, string? Command);

/// <summary>
/// HKCU-only URI handler registration with backup-once and undo (ARCHITECTURE §9).
/// <paramref name="classes"/> is HKCU\Software\Classes in production; tests pass an isolated subkey.
/// </summary>
public sealed class RegistryService(RegistryKey classes, string exePath)
{
    public static readonly string[] Schemes = ["roblox-player", "roblox"];
    public string ExpectedCommand => $"\"{exePath}\" \"%1\"";

    public static RegistryService ForCurrentUser(string exePath) =>
        new(Registry.CurrentUser.CreateSubKey(@"Software\Classes", true), exePath);

    public HandlerStatus Status(string scheme)
    {
        using var k = classes.OpenSubKey($@"{scheme}\shell\open\command");
        var cmd = k?.GetValue(null) as string;
        if (cmd is null) return new(scheme, HandlerState.Missing, null);
        return new(scheme, cmd.Equals(ExpectedCommand, StringComparison.OrdinalIgnoreCase) ? HandlerState.Registered : HandlerState.Drifted, cmd);
    }

    public void Register(string scheme, RegistryState state)
    {
        if (!state.Backup.ContainsKey(scheme)) state.Backup[scheme] = Capture(scheme); // only the first time
        using var root = classes.CreateSubKey(scheme);
        root.SetValue(null, "URL: Roblox Protocol");
        root.SetValue("URL Protocol", "");
        using (var i = root.CreateSubKey("DefaultIcon")) i.SetValue(null, exePath + ",0");
        using (var c = root.CreateSubKey(@"shell\open\command")) c.SetValue(null, ExpectedCommand);
        state.RegisteredAt ??= DateTime.UtcNow.ToString("o");
        state.ExePath = exePath;
    }

    /// <summary>Restores the previous owner only if Halex still owns the key; if something else took over, leaves it alone.</summary>
    public void Unregister(string scheme, RegistryState state)
    {
        if (Status(scheme).State != HandlerState.Registered) return;
        state.Backup.TryGetValue(scheme, out var b);
        if (b is null || !b.Existed) { classes.DeleteSubKeyTree(scheme, false); return; }
        using var root = classes.CreateSubKey(scheme);
        root.SetValue(null, b.Default ?? "");
        if (b.UrlProtocolPresent) root.SetValue("URL Protocol", ""); else root.DeleteValue("URL Protocol", false);
        if (b.Icon is not null) { using var i = root.CreateSubKey("DefaultIcon"); i.SetValue(null, b.Icon); } else root.DeleteSubKeyTree("DefaultIcon", false);
        if (b.Command is not null) { using var c = root.CreateSubKey(@"shell\open\command"); c.SetValue(null, b.Command); }
        else root.DeleteSubKeyTree("shell", false);
        state.Backup.Remove(scheme);
    }

    private RegistryBackup Capture(string scheme)
    {
        using var root = classes.OpenSubKey(scheme);
        if (root is null) return new() { Existed = false };
        using var cmd = root.OpenSubKey(@"shell\open\command");
        using var ico = root.OpenSubKey("DefaultIcon");
        return new()
        {
            Existed = true,
            Default = root.GetValue(null) as string,
            UrlProtocolPresent = root.GetValue("URL Protocol") is not null,
            Command = cmd?.GetValue(null) as string,
            Icon = ico?.GetValue(null) as string,
        };
    }
}
