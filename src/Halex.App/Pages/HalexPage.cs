using System.Windows;
using System.Windows.Controls;
using Halex.Config;
using Halex.Core;
using Wpf.Ui.Controls;

namespace Halex.App;

internal sealed class HalexPage : UserControl
{
    private readonly AppHost _h; private readonly Leader _leader;
    private StackPanel _body = new(), _update = new();

    public HalexPage(AppHost h, Leader leader)
    {
        _h = h; _leader = leader;
        Content = Ui.Page("Halex", "Configure options related to Halex's behaviour itself.", out _body);
        var s = h.Settings;
        _body.Children.Add(Ui.Section("Updates")); _body.Children.Add(_update);
        _body.Children.Add(Ui.Toggle("Automatically update Halex", "Halex checks at most every 6 hours, when you start it or join a game, and installs a new version when it closes. Updates are verified with a signature before use. Turning this off also stops safety notices.", s.Updates.Enabled, v => { s.Updates.Enabled = v; h.SaveSettings(); }));
        _body.Children.Add(Ui.Section("Privacy"));
        _body.Children.Add(Ui.Card("No telemetry", "Halex doesn't send analytics. The only addresses it contacts are Roblox's own servers, GitHub for updates, and optional integrations you turn on."));
        _body.Children.Add(Ui.Section("Diagnostics"));
        _body.Children.Add(Ui.Buttons("Export diagnostic data", "Gather scrubbed logs and settings you can share to troubleshoot a problem. Nothing is uploaded.",
            ("Export…", () =>
            {
                var d = new Microsoft.Win32.SaveFileDialog { FileName = "halex-diagnostics.zip", Filter = "Zip|*.zip" }; if (d.ShowDialog() != true) return;
                var r = Diagnostics.Export(h.Paths, d.FileName, AppHost.Version, new VersionStore(h.Paths).List());
                Ui.Info($"Saved {r.Files} files with {r.Redactions} redaction(s). Review the zip before sharing.");
            }, true), ("Open logs", () => Ui.Open(h.Paths.Logs), false)));

        _body.Children.Add(Ui.Section("Setup"));
        _body.Children.Add(Ui.Action("Import from Bloxstrap", "Copies FastFlags, content mods and the Discord switch from Bloxstrap or a fork installed in its folder.", "Import…", () =>
        {
            if (BloxstrapImport.Scan(BloxstrapImport.DefaultDir) is not { } f) { Ui.Info("No Bloxstrap setup found on this PC."); return; }
            if (!Ui.Confirm($"Found {f.Flags.Count} FastFlags and {f.ModFiles.Count} mod files." + (f.SkippedFlags > 0 ? $"\n{f.SkippedFlags} invalid flags are left out." : "") + "\n\nFlags you already set in Halex are kept.", "Import")) return;
            BloxstrapImport.Apply(f, h); Ui.Info("Imported. It applies the next time you launch.");
        }));
        _body.Children.Add(Ui.Action("Welcome screen", "Go through the first-start choices again.", "Open", () => new WelcomeWindow(h, leader) { Owner = Window.GetWindow(this) }.ShowDialog()));

        _body.Children.Add(Ui.Advanced(
            Ui.Choice("Update channel", "stable only gets finished releases; prerelease also gets test builds.", ["stable", "prerelease"], s.Updates.Channel, v => { s.Updates.Channel = v; h.SaveSettings(); }),
            Ui.Choice("Log level", "Applies after restart.", ["Information", "Debug", "Warning"], s.Diagnostics.LogLevel, v => { s.Diagnostics.LogLevel = v; h.SaveSettings(); }),
            Ui.Number("Keep logs for (days)", "1–90.", s.Diagnostics.RetainDays, 1, 90, v => { s.Diagnostics.RetainDays = (int)v; h.SaveSettings(); }),
            Ui.Action("Reset all settings", "Back to Halex's defaults. Flags, mods and profiles are not touched.", "Reset", () =>
            {
                if (!Ui.Confirm("Reset every setting to Halex's defaults? Flags, mods and profiles are not touched.", "Reset")) return;
                h.SettingsStore.Value = new Settings(); h.SaveSettings(); Appearance.Apply(h.Settings.General); L.Load(h.Settings.General.Language); leader.RefreshTray(); leader.Reopen("Halex");
            })));

        Loaded += (_, _) => { leader.Updates.Changed += OnChanged; Render(); }; Unloaded += (_, _) => leader.Updates.Changed -= OnChanged;
        Render();
    }

    private void OnChanged() => Dispatcher.InvokeAsync(Render);

    private void Render()
    {
        var u = _leader.Updates; _update.Children.Clear();
        _update.Children.Add(Ui.Card($"Halex {UpdateService.Current}", u.State switch
        {
            UpdateState.NotConfigured => "Updates aren't configured for this build.",
            UpdateState.Checking => "Checking for updates…",
            UpdateState.UpToDate => "You're up to date.",
            UpdateState.Available => $"Version {u.Latest!.Version} is available.",
            UpdateState.Downloading => $"Downloading and verifying {u.Latest!.Version}… {u.Progress:P0}",
            UpdateState.Ready => $"Version {u.Latest!.Version} is verified and ready.",
            UpdateState.Failed => u.Error,
            _ => "Not checked yet.",
        }, UpdateButtons(u), SymbolRegular.ArrowSync24));
    }

    private UIElement UpdateButtons(UpdateService u)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        switch (u.State)
        {
            case UpdateState.Available: sp.Children.Add(Ui.Btn("Download", async () => await u.DownloadAsync(), true)); sp.Children.Add(Ui.Btn("Skip this version", u.SkipThisVersion)); break;
            case UpdateState.Ready: sp.Children.Add(Ui.Btn("Restart to update", _leader.RestartForUpdate, true)); break;
            case UpdateState.Checking or UpdateState.Downloading or UpdateState.NotConfigured: break;
            default: sp.Children.Add(Ui.Btn("Check now", async () => await u.CheckAsync(force: true, download: true))); break;
        }
        return sp;
    }
}
