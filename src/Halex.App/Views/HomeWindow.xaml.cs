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
        leader.StateChanged += OnState; leader.Updates.Changed += OnState;
        Closed += (_, _) => { leader.StateChanged -= OnState; leader.Updates.Changed -= OnState; };
        Localize(); Render();
        IsVisibleChanged += (_, e) => { if (e.NewValue is true) { Motion.EnterEach(Main.Children.Cast<UIElement>().Skip(1)); Motion.Grow(LogoImg, 0.85); Motion.EnterEach(StatusHost.Children.Cast<UIElement>()); } };
        _ = leader.Updates.CheckAsync(force: false, download: true);
    }

    internal void Localize()
    {
        Footer.Text = L.T("Version") + $" {AppHost.Version}"; StatusTitle.Text = L.T("Status");
        LaunchBtn.Content = L.T("Launch"); SettingsBtn.Content = L.T("Settings"); AboutBtn.Content = L.T("About");
        SafeBtn.Content = L.T("Safe launch"); SafeBtn.ToolTip = L.T("Start Roblox once without your FastFlags, engine settings and mods. Use it to check whether one of them causes a problem.");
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
        PlayerSub.Text = L.T(installed ? "Installed and ready" : "Installs the first time you launch");
        var cards = StatusHost.Children; cards.Clear();
        if (_h.State.Compat is { Message: { Length: > 0 } msg } cp)
            cards.Add(Ui.Card("Notice from Halex", msg + (cp.Disable.Count > 0 ? Environment.NewLine + L.T("Turned off for now:") + " " + string.Join(", ", cp.Disable) : ""), null, SymbolRegular.Warning24));

        var reg = _h.State.Registry;
        if (reg.ContestedBy is { } other)
            cards.Add(Ui.Buttons("Another launcher keeps taking your Roblox links", other.Length > 90 ? other[..90] + "…" : other,
                ("Use Halex", Register, true), ("Leave them", () => { _h.RestoreHandlers(); _leader.NotifyChanged(); }, false)));
        else if (RegistryService.Schemes.Select(_h.Registry.Status).Any(s => s.State != HandlerState.Registered))
            cards.Add(Ui.Action("Not your Roblox launcher yet", "Join buttons on roblox.com still open another launcher.", "Set up", Register, true));
        else cards.Add(Ui.Card("Roblox links open Halex", "Join buttons on roblox.com start here.", null, SymbolRegular.CheckmarkCircle24));

        var problems = _h.Notices.Concat(_h.State.LastNotices).Distinct().ToList();
        if (problems.Count > 0)
            cards.Add(Ui.Buttons("Worth knowing", string.Join("\n", problems.Take(5)) + (problems.Count > 5 ? $"\n+{problems.Count - 5}" : ""),
                ("Dismiss", () => { _h.Notices.Clear(); _h.State.LastNotices.Clear(); _h.SaveState(); Render(); }, false)));

        var u = _leader.Updates;
        cards.Add(u.State switch
        {
            UpdateState.Available => Ui.Card($"Halex {u.Latest!.Version} available", "A new version can be downloaded.", Ui.Btn("Download", async () => await u.DownloadAsync(), true), SymbolRegular.ArrowDownload24),
            UpdateState.Downloading => Ui.Card("Updating Halex", L.T("Downloading and verifying…") + $" {u.Progress:P0}", null, SymbolRegular.ArrowSync24),
            UpdateState.Ready => Ui.Card($"Halex {u.Latest!.Version} is ready", "It installs when you restart.", Ui.Btn("Restart", _leader.RestartForUpdate, true), SymbolRegular.ArrowSync24),
            UpdateState.Failed => Ui.Card("Update problem", u.Error, Ui.Btn("Retry", async () => await u.CheckAsync(force: true, download: true)), SymbolRegular.Warning24),
            UpdateState.UpToDate => Ui.Card("Halex is up to date", null, null, SymbolRegular.Checkmark24),
            UpdateState.Checking => Ui.Card("Checking for updates…", null, null, SymbolRegular.ArrowSync24),
            UpdateState.NotConfigured => Ui.Card("Updates aren't configured for this build.", null, null, SymbolRegular.Info24),
            _ => Ui.Card($"Halex {AppHost.Version}", _h.Settings.Updates.Enabled ? LastCheck() : "Automatic updates are off.", Ui.Btn("Check now", async () => await u.CheckAsync(force: true, download: true)), SymbolRegular.Info24),
        });
    }

    private string LastCheck() => DateTime.TryParse(_h.State.SelfUpdate.LastCheckAt, null, System.Globalization.DateTimeStyles.RoundtripKind, out var t) ? L.T("Last checked for updates:") + $" {t.ToLocalTime():g}" : L.T("Not checked yet.");

    private void Register()
    {
        try { _h.RegisterAll(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { Ui.Info(L.T("Couldn't change the Roblox links:") + " " + e.Message); Serilog.Log.Warning(e, "register failed"); }
        _leader.NotifyChanged();
    }

    private void OnLaunch(object s, RoutedEventArgs e) => _ = _leader.LaunchRoblox();
    private void OnSafeLaunch(object s, RoutedEventArgs e) => _ = _leader.LaunchRoblox(safe: true);
    private void OnSettings(object s, RoutedEventArgs e) => _leader.ShowSettings();
    private void OnAbout(object s, RoutedEventArgs e) => _leader.ShowSettings("About");
    private void OnGithub(object s, RoutedEventArgs e) => Ui.Open($"https://github.com/{Release.Repo}");
}
