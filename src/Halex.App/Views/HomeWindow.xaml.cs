using System.ComponentModel;
using System.Windows;
using Halex.Core;
using Wpf.Ui.Controls;

namespace Halex.App;

public partial class HomeWindow : FluentWindow
{
    private readonly AppHost _h;
    private readonly Leader _leader;

    internal HomeWindow(AppHost h, Leader leader)
    {
        InitializeComponent();
        _h = h; _leader = leader;
        Footer.Text = $"Version {AppHost.Version}";
        leader.StateChanged += OnState; leader.Updates.Changed += OnState;
        Closed += (_, _) => { leader.StateChanged -= OnState; leader.Updates.Changed -= OnState; };
        Render();
        _ = leader.Updates.CheckAsync(force: false, download: _h.Settings.Updates.Enabled);
    }

    private void OnState() => Dispatcher.InvokeAsync(Render);

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_leader.HideInsteadOfClose) { e.Cancel = true; Hide(); _leader.RefreshTray(); return; }
        base.OnClosing(e);
    }

    private void Render()
    {
        var store = new VersionStore(_h.Paths); var cur = _h.State.CurrentVersion;
        var installed = cur is not null && store.IsComplete(cur);
        PlayerSub.Text = installed ? "Installed and ready" : "Installs the first time you launch";
        StatusHost.Children.Clear();
        if (_h.State.Compat is { Message: { Length: > 0 } msg } cp)
            StatusHost.Children.Add(Ui.Card("Notice from Halex", msg + (cp.Disable.Count > 0 ? Environment.NewLine + "Turned off for now: " + string.Join(", ", cp.Disable) : ""), null, SymbolRegular.Warning24));

        var any = RegistryService.Schemes.Select(_h.Registry.Status).Any(s => s.State != HandlerState.Registered);
        StatusHost.Children.Add(any
            ? Ui.Card("Not your Roblox launcher yet", "Join buttons on roblox.com still open another launcher.", Ui.Btn("Set up", () => { _h.RegisterAll(); _leader.NotifyChanged(); }, true))
            : Ui.Card("Roblox links open Halex", "Join buttons on roblox.com start here.", null, SymbolRegular.CheckmarkCircle24));
        StatusHost.Children.Add(Ui.Card("Roblox", installed ? $"{cur}" : "Not installed yet", null, SymbolRegular.Box24));

        var u = _leader.Updates;
        StatusHost.Children.Add(u.State switch
        {
            UpdateState.Available => Ui.Card($"Halex {u.Latest!.Version} available", "A new version can be downloaded.", Ui.Btn("Download", async () => await u.DownloadAsync(), true), SymbolRegular.ArrowDownload24),
            UpdateState.Downloading => Ui.Card("Updating Halex", "Downloading and verifying…", null, SymbolRegular.ArrowSync24),
            UpdateState.Ready => Ui.Card($"Halex {u.Latest!.Version} is ready", "It installs when you restart.", Ui.Btn("Restart", _leader.RestartForUpdate, true), SymbolRegular.ArrowSync24),
            UpdateState.Failed => Ui.Card("Update problem", u.Error, Ui.Btn("Retry", async () => await u.CheckAsync(force: true)), SymbolRegular.Warning24),
            UpdateState.NotConfigured => Ui.Card("Halex is up to date", "Updates aren't configured for this build.", null, SymbolRegular.Checkmark24),
            _ => Ui.Card("Halex is up to date", $"Version {AppHost.Version}", null, SymbolRegular.Checkmark24),
        });
    }

    private void OnLaunch(object s, RoutedEventArgs e) => _ = _leader.LaunchRoblox();
    private void OnSettings(object s, RoutedEventArgs e) => _leader.ShowSettings();
    private void OnAbout(object s, RoutedEventArgs e) => _leader.ShowSettings("About");
    private void OnGithub(object s, RoutedEventArgs e) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo($"https://github.com/{Release.Repo}") { UseShellExecute = true })?.Dispose();
}
