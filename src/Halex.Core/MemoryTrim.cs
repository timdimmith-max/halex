using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Halex.Core;

/// <summary>Give memory back while Halex sits idle (watching a game with no window). Own process only.</summary>
public static class MemoryTrim
{
    [DllImport("psapi.dll")] private static extern bool EmptyWorkingSet(IntPtr process);

    public static void Trim()
    {
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        using var me = Process.GetCurrentProcess();
        _ = EmptyWorkingSet(me.Handle);
    }
}
