using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Controls;

namespace Halex.App;

public partial class SettingsWindow : FluentWindow
{
    private readonly Dictionary<string, Func<FrameworkElement>> _pages;
    private readonly Leader _leader;

    internal SettingsWindow(AppHost h, Leader leader, string? start = null)
    {
        InitializeComponent();
        _leader = leader;
        _pages = new()
        {
            ["Integrations"] = () => new IntegrationsPage(h),
            ["Bootstrapper"] = () => new BootstrapperPage(h, leader),
            ["Mods"] = () => new ModsPage(h),
            ["Engine Settings"] = () => new EnginePage(h),
            ["FastFlags"] = () => new FlagsPage(h),
            ["Appearance"] = () => new AppearancePage(h, leader),
            ["Halex"] = () => new HalexPage(h, leader),
            ["About"] = () => new AboutPage(h),
        };
        AddNav(NavTop, "Integrations", SymbolRegular.PlugConnected24);
        AddNav(NavTop, "Bootstrapper", SymbolRegular.Rocket24);
        AddNav(NavTop, "Mods", SymbolRegular.PuzzlePiece24);
        AddNav(NavTop, "Engine Settings", SymbolRegular.TopSpeed24);
        AddNav(NavTop, "FastFlags", SymbolRegular.Flag24);
        AddNav(NavTop, "Appearance", SymbolRegular.PaintBrush24);
        AddNav(NavBottom, "Halex", SymbolRegular.Settings24);
        AddNav(NavBottom, "About", SymbolRegular.Info24);
        Go(start ?? "Integrations");
    }

    private void AddNav(Panel host, string name, SymbolRegular icon)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new SymbolIcon(icon) { FontSize = 18, Margin = new Thickness(0, 0, 14, 0) });
        row.Children.Add(new TextBlock { Text = name, FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
        var r = new RadioButton { Content = row, Tag = name, GroupName = "nav", Style = (Style)Application.Current.Resources["HalexNavItem"] };
        r.Checked += (_, _) => Host.Content = _pages[name]();
        host.Children.Add(r);
    }

    public void Go(string name)
    {
        foreach (var r in NavTop.Children.OfType<RadioButton>().Concat(NavBottom.Children.OfType<RadioButton>()))
            if ((string)r.Tag == name) { r.IsChecked = true; return; }
    }

    private void OnClose(object s, RoutedEventArgs e) => Close();
}
