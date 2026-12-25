using System.Runtime.InteropServices;
using Halex.Config;
using Microsoft.Win32;

namespace Halex.Core;

/// <summary>Per-user install of Halex itself: copy to %LocalAppData%\Halex\App, Apps &amp; Features entry, clean uninstall (ARCHITECTURE §9.5).</summary>
public static class SelfInstall
{
    public const string DefaultUninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Halex";
    private const string UninstallKey = DefaultUninstallKey;
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool MoveFileExW(string from, string? to, int flags);

    public static string TargetExe(Paths p) => Path.Combine(p.App, "Halex.exe");

    /// <summary>Copy the running exe to the stable App path (registry always points there). A running target is renamed aside first.</summary>
    public static string EnsureCopied(Paths p, string? source = null)
    {
        source ??= Environment.ProcessPath ?? throw new InvalidOperationException("no process path");
        var dst = TargetExe(p);
        if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(dst), StringComparison.OrdinalIgnoreCase)) return dst;
        Directory.CreateDirectory(p.App);
        try { File.Copy(source, dst, true); }
        catch (IOException) { File.Move(dst, dst + ".old", true); File.Copy(source, dst, true); }
        return dst;
    }

    public static void WriteUninstallEntry(string exe, string version, string key = UninstallKey)
    {
        using var k = Registry.CurrentUser.CreateSubKey(key);
        k.SetValue("DisplayName", "Halex"); k.SetValue("DisplayVersion", version); k.SetValue("Publisher", "Halex");
        k.SetValue("InstallLocation", Path.GetDirectoryName(exe)!); k.SetValue("DisplayIcon", exe + ",0");
        k.SetValue("UninstallString", $"\"{exe}\" --uninstall"); k.SetValue("NoModify", 1); k.SetValue("NoRepair", 1);
    }

    /// <summary>Restores the previous URI handlers, removes Halex's entries and data. Never touches %LocalAppData%\Roblox.</summary>
    public static IReadOnlyList<string> Uninstall(Paths p, RegistryService reg, RegistryState state, bool purge, bool selfDelete = true, string uninstallKey = UninstallKey)
    {
        var log = new List<string>();
        foreach (var s in RegistryService.Schemes)
        {
            var st = reg.Status(s).State;
            reg.Unregister(s, state);
            log.Add(st == HandlerState.Registered ? $"{s}: handler restored" : $"{s}: not owned by Halex, left untouched");
        }
        state.RegisteredAt = null; state.RecentRepairs.Clear(); state.ContestedBy = null;
        // after the links: an installer deletes Halex.exe whatever we return, and links must never point at a missing exe
        if (ProcessProbe.PlayerRunningIn(p.Versions)) throw new HalexException("HLX-UNI-001", "close Roblox sessions started by Halex first");
        try { Registry.CurrentUser.DeleteSubKeyTree(uninstallKey, false); log.Add("removed Apps & Features entry"); } catch (Exception e) when (e is UnauthorizedAccessException or IOException) { }

        foreach (var d in purge ? new[] { p.Versions, p.Cache, p.Temp, p.Mods, p.Logs, p.Config } : [p.Versions, p.Cache, p.Temp])
            if (Directory.Exists(d)) { try { Directory.Delete(d, true); log.Add("deleted " + Path.GetFileName(d)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.Add($"could not delete {Path.GetFileName(d)}: {e.Message}"); } }
        if (!purge) log.Add("kept Config and Mods (use --purge to remove)");

        if (selfDelete && Directory.Exists(p.App))
        {
            foreach (var f in Directory.EnumerateFiles(p.App))
                try { File.Delete(f); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    if (!MoveFileExW(f, null, 4)) log.Add("could not schedule delete: " + f); // 4 = MOVEFILE_DELAY_UNTIL_REBOOT
                    else log.Add("running exe will be removed at next reboot");
                }
        }
        return log;
    }
}
