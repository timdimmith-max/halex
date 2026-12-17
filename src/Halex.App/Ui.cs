using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Wpf.Ui.Controls;
using W = Wpf.Ui.Controls;

namespace Halex.App;

/// <summary>Control factory for Fluent "card" settings rows (title + description on the left, control on the right).</summary>
internal static class Ui
{
    private static Style S(string k) => (Style)Application.Current.Resources[k];
    private static Brush R(string k) => (Brush)Application.Current.Resources[k];

    public static BitmapImage Logo { get; } = new(new Uri("pack://application:,,,/Assets/halex.png"));

    /// <summary>Scrollable page: big title, optional subtitle, then a stack for cards.</summary>
    public static ScrollViewer Page(string title, string? subtitle, out StackPanel body)
    {
        body = new StackPanel { Margin = new Thickness(0, 0, 24, 24) };
        var root = new StackPanel();
        root.Children.Add(new TextBlock { Text = title, Style = S("HalexPageTitle"), Margin = new Thickness(0, 0, 0, 4) });
        if (subtitle is not null) root.Children.Add(new TextBlock { Text = subtitle, Style = S("HalexDim"), FontSize = 13, Margin = new Thickness(0, 0, 0, 10) });
        root.Children.Add(body);
        return new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 8, 0) };
    }

    public static TextBlock Section(string t, string? desc = null) => new() { Text = t, Style = S("HalexSection") };
    public static TextBlock Note(string t) => new() { Text = t, Style = S("HalexDim"), Margin = new Thickness(2, 0, 0, 8) };
    public static TextBlock Warn(string t) => new() { Text = t, TextWrapping = TextWrapping.Wrap, Foreground = R("SystemFillColorCautionBrush"), Margin = new Thickness(2, 2, 0, 6) };

    /// <summary>The base card: [title / description] ........ [control].</summary>
    public static Border Card(string title, string? desc, UIElement? control = null, SymbolRegular? icon = null)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        left.Children.Add(new TextBlock { Text = title, Style = S("HalexCardTitle") });
        if (!string.IsNullOrEmpty(desc)) left.Children.Add(new TextBlock { Text = desc, Style = S("HalexDim"), Margin = new Thickness(0, 2, 0, 0) });
        if (icon is { } ic) { var h = new StackPanel { Orientation = Orientation.Horizontal }; h.Children.Add(new SymbolIcon(ic) { FontSize = 20, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center }); h.Children.Add(left); g.Children.Add(h); }
        else g.Children.Add(left);
        if (control is FrameworkElement fe) { fe.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(fe, 1); g.Children.Add(fe); }
        return new Border { Style = S("HalexCard"), Child = g };
    }

    public static Border Toggle(string title, string? desc, bool value, Action<bool> on)
    {
        var t = new ToggleSwitch { IsChecked = value, OnContent = "", OffContent = "" };
        t.Click += (_, _) => on(t.IsChecked == true);
        return Card(title, desc, t);
    }

    public static Border Action(string title, string? desc, string button, Action on, bool primary = false, SymbolRegular? icon = null)
    {
        var b = new W.Button { Content = button, Appearance = primary ? ControlAppearance.Primary : ControlAppearance.Secondary, MinWidth = 96 };
        if (icon is { } ic) b.Icon = new SymbolIcon(ic);
        b.Click += (_, _) => on();
        return Card(title, desc, b);
    }

    /// <summary>Text on top, buttons underneath (keeps long descriptions readable).</summary>
    public static Border Buttons(string title, string? desc, params (string Text, Action On, bool Primary)[] buttons)
    {
        var col = new StackPanel();
        col.Children.Add(new TextBlock { Text = title, Style = S("HalexCardTitle") });
        if (!string.IsNullOrEmpty(desc)) col.Children.Add(new TextBlock { Text = desc, Style = S("HalexDim"), Margin = new Thickness(0, 2, 0, 0) });
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        foreach (var (text, on, primary) in buttons)
        {
            var b = new W.Button { Content = text, Appearance = primary ? ControlAppearance.Primary : ControlAppearance.Secondary, Margin = new Thickness(0, 0, 8, 0) };
            b.Click += (_, _) => on(); sp.Children.Add(b);
        }
        col.Children.Add(sp);
        return new Border { Style = S("HalexCard"), Child = col };
    }

    public static Border Choice(string title, string? desc, string[] options, string selected, Action<string> on, double width = 170)
    {
        var c = new ComboBox { Width = width, ItemsSource = options, SelectedItem = options.Contains(selected) ? selected : options[0] };
        c.SelectionChanged += (_, _) => { if (c.SelectedItem is string s && s != selected) { selected = s; on(s); } };
        return Card(title, desc, c);
    }

    public static Border Text(string title, string? desc, string value, Action<string> commit, double width = 200)
    {
        var t = new W.TextBox { Text = value, Width = width };
        t.LostFocus += (_, _) => commit(t.Text);
        return Card(title, desc, t);
    }

    public static Border Number(string title, string? desc, double value, double min, double max, Action<double> on, double step = 1, double width = 130)
    {
        var n = new NumberBox { Value = value, Minimum = min, Maximum = max, SmallChange = step, Width = width, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline };
        n.ValueChanged += (_, _) => { if (n.Value is { } v) on(v); };
        return Card(title, desc, n);
    }

    /// <summary>Optional integer: empty box = null = "leave Roblox's value".</summary>
    public static Border NumberOpt(string title, string? desc, int? value, int min, int max, Action<int?> on, string placeholder = "default")
    {
        var n = new NumberBox { Value = value, Minimum = min, Maximum = max, Width = 130, PlaceholderText = placeholder, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden, ClearButtonEnabled = true };
        n.ValueChanged += (_, _) => on(n.Value is { } v ? (int)Math.Round(v) : null);
        return Card(title, desc, n);
    }

    public static W.Button Btn(string text, Action on, bool primary = false, SymbolRegular? icon = null)
    {
        var b = new W.Button { Content = text, Appearance = primary ? ControlAppearance.Primary : ControlAppearance.Secondary, Margin = new Thickness(0, 0, 8, 0) };
        if (icon is { } ic) b.Icon = new SymbolIcon(ic);
        b.Click += (_, _) => on(); return b;
    }

    public static StackPanel Row(params UIElement[] c)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 8) };
        foreach (var e in c) p.Children.Add(e);
        return p;
    }

    public static System.Windows.Controls.TextBox Editor(double height) => new()
    {
        AcceptsReturn = true, AcceptsTab = true, Height = height, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12, TextWrapping = TextWrapping.NoWrap, Margin = new Thickness(0, 0, 0, 8),
    };

    /// <summary>The per-page "Advanced" section: collapsed card that holds the page's power options.</summary>
    public static CardExpander Advanced(params UIElement[] content)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        foreach (var c in content) sp.Children.Add(c);
        return new CardExpander { Header = new TextBlock { Text = "Advanced", Style = S("HalexCardTitle") }, Content = sp, Margin = new Thickness(0, 16, 0, 0), Icon = new SymbolIcon(SymbolRegular.Wrench24) };
    }

    public static Brush Dimmed => R("TextFillColorSecondaryBrush");
    public static Brush Accent => R("AccentFillColorDefaultBrush");

    // ---- dialogs ----
    public static void Info(string text, string title = "Halex") => DialogWindow.Show(title, text, "OK", null);
    public static bool Confirm(string text, string ok = "Continue") => DialogWindow.Show("Halex", text, ok, "Cancel");
}
