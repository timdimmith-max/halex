using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Halex.Core;

/// <summary>Observation only: image path via PROCESS_QUERY_LIMITED_INFORMATION. Never reads another process's memory (SECURITY P-10).</summary>
public static class ProcessProbe
{
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageNameW(IntPtr h, int flags, StringBuilder name, ref int size);
    private const uint QueryLimited = 0x1000;

    public static string? ImagePath(int pid)
    {
        var h = OpenProcess(QueryLimited, false, pid);
        if (h == IntPtr.Zero) return null;
        try { var sb = new StringBuilder(1024); var n = sb.Capacity; return QueryFullProcessImageNameW(h, 0, sb, ref n) ? sb.ToString() : null; }
        finally { CloseHandle(h); }
    }

    /// <summary>True if a RobloxPlayerBeta.exe is running from inside <paramref name="dir"/>.</summary>
    public static bool PlayerRunningIn(string dir)
    {
        var root = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
        foreach (var p in Process.GetProcessesByName("RobloxPlayerBeta"))
            using (p) if (ImagePath(p.Id) is { } img && img.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
