using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Tray.Controls;

namespace Halex.App;

/// <summary>System tray icon with a small menu. Hosted in an off-screen window because the tray control registers when it loads.</summary>
internal sealed class TrayService : IDisposable
{
    private readonly Window _host;
    private readonly NotifyIcon _icon;
    private readonly MenuItem _close;

    public TrayService(Leader l)
    {
        var menu = new ContextMenu();
        MenuItem Item(string text, Action on) { var m = new MenuItem { Header = L.T(text) }; m.Click += (_, _) => on(); return m; }
        menu.Items.Add(Item("Open Halex", l.ShowHome));
        menu.Items.Add(Item("Settings", () => l.ShowSettings()));
        menu.Items.Add(Item("Launch Roblox", () => _ = l.LaunchRoblox()));
        _close = Item("Close Roblox", () => { if (Ui.Confirm("Close every Roblox window? Unsaved progress in a game can be lost.", "Close Roblox")) l.CloseRoblox(); }); _close.Visibility = Visibility.Collapsed; menu.Items.Add(_close);
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Check for updates", () => _ = l.Updates.CheckAsync(force: true, download: true)));
        menu.Items.Add(Item("Quit Halex", l.Quit));

        _icon = new NotifyIcon { TooltipText = "Halex", Icon = Ui.Logo, Menu = menu, MenuOnRightClick = true, FocusOnLeftClick = false };
#pragma warning disable CS8622 // WPF-UI's delegate nullability annotation differs from any lambda we can write
        _icon.LeftClick += (n, a) => l.ShowHome();
#pragma warning restore CS8622
        _host = new Window { Width = 1, Height = 1, Left = -32000, Top = -32000, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false, ResizeMode = ResizeMode.NoResize, Content = _icon };
        _host.Show();
        Serilog.Log.Information("Tray icon shown (registered={R})", _icon.IsRegistered);
    }

    public bool IsRegistered => _icon.IsRegistered;

    public void SetPlaying(bool playing)
    {
        _close.Visibility = playing ? Visibility.Visible : Visibility.Collapsed;
        _icon.TooltipText = playing ? L.T("Halex — Roblox is running") : "Halex";
    }

    public void Dispose() { try { _icon.Unregister(); _icon.Dispose(); } catch (InvalidOperationException) { } _host.Close(); }
}
