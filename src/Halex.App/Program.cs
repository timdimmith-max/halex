using System.Windows;
using Halex.Core;
using Serilog;

namespace Halex.App;

internal static class Program
{
    // Own Main: headless ops run before WPF initializes (WPF start costs ~100 ms we don't want on --repair etc.).
    private static void Restart()
    {
        var psi = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        foreach (var a in Environment.GetCommandLineArgs().Skip(1)) psi.ArgumentList.Add(a);
        System.Diagnostics.Process.Start(psi)?.Dispose();
    }

    [STAThread]
    private static int Main(string[] args)
    {
        AppHost host;
        try { host = AppHost.Create(); }
        catch (Exception e)
        {
            // no settings, no log: most likely right after an update that can't read the old files. Go back if we can, otherwise say so.
            var exe = Environment.ProcessPath!;
            try { if (SelfUpdater.Rollback(exe)) { Restart(); return 1; } } catch (Exception io) when (io is IOException or UnauthorizedAccessException) { }
            if (!args.Contains("--quiet")) MessageBox.Show($"Halex couldn't read its settings and will close.\n\n{Redactor.Scrub(e.Message)}\n\nFolder: {Paths.Default.Config}", "Halex");
            return 1;
        }
        try
        {
            if (args.Contains("--uninstall-check")) return ProcessProbe.PlayerRunningIn(host.Paths.Versions) ? 1 : 0;
            if (args.Contains("--uninstall")) return Headless.Uninstall(host, args.Contains("--purge"), args.Contains("--keep-files"), args.Contains("--quiet"));
            if (args.Contains("--install-handlers")) { host.RegisterAll(); return 0; }
            if (args.Contains("--repair-handlers")) return host.RepairHandlers() >= 0 ? 0 : 1;
            if (args is [.., "--export-diagnostics", var path]) return Headless.Export(host, path);
            if (args is [.., "--self-update-finish", var pid] && int.TryParse(pid, out var p)) { SelfUpdater.WaitForOld(p); args = []; }

            L.Load(host.Settings.General.Language);
            var launch = args.FirstOrDefault(a => a.StartsWith("roblox-player:", StringComparison.OrdinalIgnoreCase) || a.StartsWith("roblox://", StringComparison.OrdinalIgnoreCase));
            var coord = Coordinator.Acquire(host.CoordSuffix);
            if (!coord.IsLeader)
            {
                var msg = launch is not null ? new PipeMessage(PipeCmd.Launch, launch) : new PipeMessage(PipeCmd.ShowUi);
                if (Coordinator.SendAsync(msg, host.CoordSuffix).GetAwaiter().GetResult()) return 0;
                Thread.Sleep(250); coord = Coordinator.Acquire(host.CoordSuffix); // the leader may have just finished: take over instead of failing
                if (!coord.IsLeader) { System.Windows.MessageBox.Show(L.T("Halex is busy or not responding. Try again in a moment."), "Halex"); return 1; }
            }

            // Only the leader counts start attempts: a second process handing over its link says nothing about this build's health.
            if (host.State.SelfUpdate.PendingFrom is not null && host.RollbackIfUpdateFailed(crashed: false)) { coord.Dispose(); Restart(); return 0; }
            if (host.State.SelfUpdate.PendingFrom is null) { try { File.Delete(Environment.ProcessPath + ".old"); } catch (IOException) { } catch (UnauthorizedAccessException) { } } // left by a swap; kept while a new build is unproven

            // Direct play: no window, no Fluent/WPF start-up unless real work shows up (a download) or something fails.
            Handoff? handoff = null;
            if (launch is not null && !args.Contains("--splash-demo") && FastPath.Eligible(host))
            {
                host.PrefetchVersion();
                handoff = FastPath.Run(host, coord, launch, args.Contains("--safe"));
                if (handoff is null) { coord.Dispose(); Log.CloseAndFlush(); return 0; }
            }
            else if (launch is not null) host.PrefetchVersion(); // network round-trip overlaps WPF start-up

            var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.InitializeComponent();
            var leader = new Leader(host, app, coord);
            app.Startup += (_, _) => leader.Start(args, handoff);
            var telling = false;
            app.DispatcherUnhandledException += (_, e) =>
            {
                Log.Error(e.Exception, "unhandled UI exception");
                if (host.State.SelfUpdate.PendingFrom is not null) return; // a fresh update that can't even draw: let it crash into the rollback below
                e.Handled = true;
                if (telling) return;
                telling = true; try { Ui.Info(L.T("Something went wrong. Halex keeps running, but the last action may not have worked.") + "\n\n" + Redactor.Scrub(e.Exception.Message)); } finally { telling = false; }
            };
            return app.Run();
        }
        catch (Exception e)
        {
            Log.Fatal(e, "fatal");
            if (host.RollbackIfUpdateFailed(crashed: true)) { Log.CloseAndFlush(); Restart(); return 1; } // new build crashed on start: put the old one back
            Log.CloseAndFlush();
            MessageBox.Show($"Halex hit an unexpected error and will close.\n\n{Redactor.Scrub(e.Message)}\n\nSee the log folder: {host.Paths.Logs}", "Halex");
            return 1;
        }
    }
}

internal static class Headless
{
    /// <param name="keepFiles">installer mode: leave the App folder to the installer's own uninstaller</param>
    /// <param name="quiet">no message box (silent uninstall)</param>
    public static int Uninstall(AppHost h, bool purge, bool keepFiles = false, bool quiet = false)
    {
        try
        {
            var lines = SelfInstall.Uninstall(h.Paths, h.Registry, h.State.Registry, purge, selfDelete: !keepFiles, uninstallKey: h.UninstallKeyPath);
            h.SaveStateIfPresent();
            if (!quiet) MessageBox.Show(string.Join(Environment.NewLine, lines), "Halex uninstall");
            return 0;
        }
        catch (HalexException e) { if (!quiet) MessageBox.Show(e.Message, "Halex uninstall"); return 1; }
    }

    public static int Export(AppHost h, string path)
    {
        var r = Diagnostics.Export(h.Paths, path, AppHost.Version, new VersionStore(h.Paths).List());
        Console.WriteLine($"{r.Files} files, {r.Redactions} redactions");
        return 0;
    }
}
