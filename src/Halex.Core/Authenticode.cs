using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace Halex.Core;

/// <summary>Asks Windows whether a file carries a valid Authenticode signature, and who signed it.</summary>
public static class Authenticode
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TrustFile { public uint Size; [MarshalAs(UnmanagedType.LPWStr)] public string Path; public IntPtr Handle, Known; }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData { public uint Size; public IntPtr Policy, Sip; public uint Ui, Revocation, Choice; public IntPtr File; public uint StateAction; public IntPtr StateData, Url; public uint Flags, UiContext; public IntPtr Settings; }

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode)] private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref TrustData data);

    public static bool SignedBy(string path, string organization)
    {
        var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
        var file = new TrustFile { Size = (uint)Marshal.SizeOf<TrustFile>(), Path = path };
        var p = Marshal.AllocHGlobal(Marshal.SizeOf<TrustFile>());
        Marshal.StructureToPtr(file, p, false);
        try
        {
            // no UI, no revocation lookup (offline installs must work), cached URLs only
            var d = new TrustData { Size = (uint)Marshal.SizeOf<TrustData>(), Ui = 2, Choice = 1, File = p, Flags = 0x1000 };
            if (WinVerifyTrust(IntPtr.Zero, ref action, ref d) != 0) return false;
        }
        finally { Marshal.DestroyStructure<TrustFile>(p); Marshal.FreeHGlobal(p); }
#pragma warning disable SYSLIB0057 // no replacement API reads the signer out of a PE file
        try { using var c = X509Certificate.CreateFromSignedFile(path); return c.Subject.Contains($"O={organization}", StringComparison.Ordinal); }
        catch (System.Security.Cryptography.CryptographicException) { return false; }
#pragma warning restore SYSLIB0057
    }
}
