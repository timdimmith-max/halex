using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Wpf.Ui.Controls;

namespace Halex.App;

public partial class SettingsWindow : FluentWindow
{
    private readonly Dictionary<string, Func<FrameworkElement>> _pages;
    private readonly Wpf.Ui.Controls.TextBox _search;
    private List<(string Page, string Title)>? _index;
    private string _current = "";

    internal IEnumerable<string> PageNames => _pages.Keys;

    internal SettingsWindow(AppHost h, Leader leader, string? start = null)
    {
        InitializeComponent();
        _pages = new()
        {
            ["Integrations"] = () => new IntegrationsPage(h),
            ["Bootstrapper"] = () => new BootstrapperPage(h, leader),
            ["Mods"] = () => new ModsPage(h),
            ["Engine Settings"] = () => new EnginePage(h),
            ["FastFlags"] = () => new FlagsPage(h),
            ["Play History"] = () => new HistoryPage(h, leader),
            ["Appearance"] = () => new AppearancePage(h, leader),
            ["Halex"] = () => new HalexPage(h, leader),
            ["About"] = () => new AboutPage(),
        };
        Saved.Text = L.T("Changes are saved as you make them."); CloseBtn.Content = L.T("Close"); Bar.Title = Title = L.T("Halex Settings");
        _search = Ui.Input("Search settings", double.NaN); _search.Margin = new Thickness(0, 0, 0, 8); _search.Icon = new SymbolIcon(SymbolRegular.Search24);
        _search.TextChanged += (_, _) => Search(_search.Text.Trim());
        NavTop.Children.Add(_search);
        AddNav(NavTop, "Integrations", SymbolRegular.PlugConnected24);
        AddNav(NavTop, "Bootstrapper", SymbolRegular.Rocket24);
        AddNav(NavTop, "Mods", SymbolRegular.PuzzlePiece24);
        AddNav(NavTop, "Engine Settings", SymbolRegular.TopSpeed24);
        AddNav(NavTop, "FastFlags", SymbolRegular.Flag24);
        AddNav(NavTop, "Play History", SymbolRegular.History24);
        AddNav(NavTop, "Appearance", SymbolRegular.PaintBrush24);
        AddNav(NavBottom, "Halex", SymbolRegular.Settings24);
        AddNav(NavBottom, "About", SymbolRegular.Info24);
        Go(start ?? "Integrations");
    }

    private void AddNav(Panel host, string name, SymbolRegular icon)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new SymbolIcon(icon) { FontSize = 18, Margin = new Thickness(0, 0, 14, 0) });
        row.Children.Add(new TextBlock { Text = L.T(name), FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
        var r = Ui.Named(new RadioButton { Content = row, Tag = name, GroupName = "nav", Style = (Style)Application.Current.Resources["HalexNavItem"] }, name);
        r.Checked += (_, _) => { _current = name; Show(_pages[name]()); if (r.Template?.FindName("Bar", r) is FrameworkElement bar) Motion.Grow(bar, 0, heightOnly: true); };
        r.Click += (_, _) => { if (_search.Text.Length > 0) { _search.Text = ""; Show(_pages[name]()); } }; // leaving a search for the page that was already selected
        host.Children.Add(r);
    }

    private void Show(FrameworkElement page) { Host.Content = page; Motion.Enter(page); }

    /// <summary>Open centred on another window, but never off the screen.</summary>
    internal void PlaceOver(Window o)
    {
        if (o.WindowState != WindowState.Normal) return;
        var a = SystemParameters.WorkArea; WindowStartupLocation = WindowStartupLocation.Manual;
        double At(double pos, double size, double mine, double lo, double hi) { var p = pos + (size - mine) / 2; return pos + size < lo || pos > hi ? p : Math.Max(lo, Math.Min(p, hi - mine)); } // on another monitor: leave it there
        Left = At(o.Left, o.ActualWidth, Width, a.Left, a.Right); Top = At(o.Top, o.ActualHeight, Height, a.Top, a.Bottom);
    }

    public void Go(string name)
    {
        foreach (var r in NavTop.Children.OfType<RadioButton>().Concat(NavBottom.Children.OfType<RadioButton>()))
            if ((string)r.Tag == name) { if (r.IsChecked == true) Show(_pages[name]()); else r.IsChecked = true; return; }
    }

    // ---------- search ----------
    private void Search(string text)
    {
        if (text.Length == 0) { if (_current.Length > 0) Host.Content = _pages[_current](); return; }
        var hits = Find(text);
        Host.Content = Ui.Page("Search settings", null, out var b);
        if (hits.Count == 0) b.Children.Add(Ui.Note("Nothing found."));
        foreach (var (page, title) in hits.Take(30)) b.Children.Add(Ui.Action(title, L.T(page), "Show", () => Reveal(page, title)));
    }

    internal IReadOnlyList<(string Page, string Title)> Find(string text)
    {
        // built from the real pages on first use, so it can't go out of date
        _index ??= [.. _pages.SelectMany(p => Cards(p.Value()).Select(c => (p.Key, (string)c.Tag)).Distinct())];
        return [.. _index.Where(x => x.Title.Contains(text, StringComparison.CurrentCultureIgnoreCase) || L.T(x.Page).Contains(text, StringComparison.CurrentCultureIgnoreCase))];
    }

    private static IEnumerable<Border> Cards(DependencyObject root)
    {
        if (root is Border { Tag: string } b) yield return b;
        foreach (var c in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()) foreach (var x in Cards(c)) yield return x;
    }

    private void Reveal(string page, string title)
    {
        _search.Text = ""; Go(page);
        if (Host.Content is not DependencyObject root || Cards(root).FirstOrDefault(c => (string)c.Tag == title) is not { } card) return;
        for (DependencyObject? p = card; p is not null; p = LogicalTreeHelper.GetParent(p)) if (p is CardExpander x) x.IsExpanded = true;
        Dispatcher.InvokeAsync(() => { card.BringIntoView(); card.BorderBrush = Ui.Accent; }, DispatcherPriority.ContextIdle);
    }

    private void OnClose(object s, RoutedEventArgs e) => Close();
}
