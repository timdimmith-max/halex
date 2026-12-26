using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Wpf.Ui.Controls;
using W = Wpf.Ui.Controls;

namespace Halex.App;

/// <summary>
/// Control factory for Fluent "card" settings rows (title + description on the left, control on the right).
/// Also the one place that translates text and names controls for screen readers, so pages just pass English.
/// </summary>
internal static class Ui
{
    private static Style S(string k) => (Style)Application.Current.Resources[k];
    private static Brush R(string k) => (Brush)Application.Current.Resources[k];

    public static BitmapImage Logo { get; } = new(new Uri("pack://application:,,,/Halex;component/Assets/halex.png"));

    /// <summary>Scrollable page: big title, optional subtitle, then a stack for cards.</summary>
    public static ScrollViewer Page(string title, string? subtitle, out StackPanel body)
    {
        body = new StackPanel { Margin = new Thickness(0, 0, 24, 24) };
        var root = new StackPanel();
        root.Children.Add(new TextBlock { Text = L.T(title), Style = S("HalexPageTitle"), Margin = new Thickness(0, 0, 0, 4) });
        if (subtitle is not null) root.Children.Add(new TextBlock { Text = L.T(subtitle), Style = S("HalexDim"), FontSize = 13, Margin = new Thickness(0, 0, 0, 10) });
        root.Children.Add(body);
        return new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 8, 0) };
    }

    public static TextBlock Section(string t)
    {
        var b = new TextBlock { Text = L.T(t), Style = S("HalexSection") };
        AutomationProperties.SetHeadingLevel(b, AutomationHeadingLevel.Level2);
        return b;
    }
    public static TextBlock Note(string t) => new() { Text = L.T(t), Style = S("HalexDim"), Margin = new Thickness(2, 0, 0, 8) };
    public static TextBlock Warn(string t) => new() { Text = L.T(t), TextWrapping = TextWrapping.Wrap, Foreground = R("SystemFillColorCautionBrush"), Margin = new Thickness(2, 2, 0, 6) };

    /// <summary>Name an input for screen readers: the visible label is a separate text block they can't connect to it.</summary>
    public static T Named<T>(T e, string name, string? help = null) where T : UIElement
    {
        AutomationProperties.SetName(e, L.T(name));
        if (!string.IsNullOrEmpty(help)) AutomationProperties.SetHelpText(e, L.T(help));
        return e;
    }

    /// <summary>The base card: [title / description] ........ [control]. Tag holds the title for settings search.</summary>
    public static Border Card(string title, string? desc, UIElement? control = null, SymbolRegular? icon = null)
    {
        var g = new Grid();
        if (icon is not null) g.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var left = Texts(title, desc); left.VerticalAlignment = VerticalAlignment.Center; left.Margin = new Thickness(0, 0, 16, 0);
        if (icon is { } ic) { g.Children.Add(new SymbolIcon(ic) { FontSize = 20, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center }); Grid.SetColumn(left, 1); }
        g.Children.Add(left);
        if (control is FrameworkElement fe) { fe.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(fe, icon is null ? 1 : 2); g.Children.Add(fe); }
        if (control is Control and not W.Button) Named(control, title, desc);
        return new Border { Style = S("HalexCard"), Child = g, Tag = L.T(title) };
    }

    private static StackPanel Texts(string title, string? desc)
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = L.T(title), Style = S("HalexCardTitle") });
        if (!string.IsNullOrEmpty(desc)) sp.Children.Add(new TextBlock { Text = L.T(desc), Style = S("HalexDim"), Margin = new Thickness(0, 2, 0, 0) });
        return sp;
    }

    public static ToggleSwitch Switch(bool value, Action<bool> on, string? name = null)
    {
        var t = new ToggleSwitch { IsChecked = value, OnContent = "", OffContent = "" };
        if (name is not null) Named(t, name);
        t.Click += (_, _) => on(t.IsChecked == true);
        return t;
    }

    public static Border Toggle(string title, string? desc, bool value, Action<bool> on) => Card(title, desc, Switch(value, on));

    public static Border Action(string title, string? desc, string button, Action on, bool primary = false, SymbolRegular? icon = null)
    {
        var b = Btn(button, on, primary, icon); b.MinWidth = 96; b.Margin = default;
        AutomationProperties.SetHelpText(b, L.T(title));
        return Card(title, desc, b);
    }

    /// <summary>Text on top, buttons underneath (keeps long descriptions readable).</summary>
    public static Border Buttons(string title, string? desc, params (string Text, Action On, bool Primary)[] buttons)
    {
        var col = Texts(title, desc);
        var sp = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var (text, on, primary) in buttons) { var b = Btn(text, on, primary); b.Margin = new Thickness(0, 0, 8, 4); AutomationProperties.SetHelpText(b, L.T(title)); sp.Children.Add(b); }
        col.Children.Add(sp);
        return new Border { Style = S("HalexCard"), Child = col, Tag = L.T(title) };
    }

    public static Border Choice(string title, string? desc, string[] options, string selected, Action<string> on, double width = 170)
    {
        var c = new ComboBox { Width = width, ItemsSource = options.Select(L.T).ToArray(), SelectedIndex = Math.Max(0, Array.IndexOf(options, selected)) };
        var last = c.SelectedIndex;
        c.SelectionChanged += (_, _) => { if (c.SelectedIndex >= 0 && c.SelectedIndex != last) { last = c.SelectedIndex; on(options[last]); } };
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
        var n = new NumberBox { Value = value, Minimum = min, Maximum = max, Width = 130, PlaceholderText = L.T(placeholder), SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden, ClearButtonEnabled = true };
        n.ValueChanged += (_, _) => on(n.Value is { } v ? (int)Math.Round(v) : null);
        return Card(title, desc, n);
    }

    public static W.Button Btn(string text, Action on, bool primary = false, SymbolRegular? icon = null)
    {
        var b = new W.Button { Content = L.T(text), Appearance = primary ? ControlAppearance.Primary : ControlAppearance.Secondary, Margin = new Thickness(0, 0, 8, 0) };
        if (icon is { } ic) b.Icon = new SymbolIcon(ic);
        b.Click += (_, _) => on(); return b;
    }

    /// <summary>Icon-only button: the name is read by screen readers and shown as a tooltip.</summary>
    public static W.Button IconBtn(string name, SymbolRegular icon, Action on)
    {
        var b = Btn("", on, false, icon); b.ToolTip = L.T(name);
        return Named(b, name);
    }

    public static WrapPanel Row(params UIElement[] c)
    {
        var p = new WrapPanel { Margin = new Thickness(0, 2, 0, 8) };
        foreach (var e in c) p.Children.Add(e);
        return p;
    }

    /// <summary>Small input used in rows; the placeholder doubles as its accessible name.</summary>
    public static W.TextBox Input(string placeholder, double width) => Named(new W.TextBox { PlaceholderText = L.T(placeholder), Width = width, Margin = new Thickness(0, 0, 8, 0) }, placeholder);

    public static System.Windows.Controls.TextBox Editor(double height, string name) => Named(new System.Windows.Controls.TextBox
    {
        AcceptsReturn = true, AcceptsTab = false, Height = height, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12, TextWrapping = TextWrapping.NoWrap, Margin = new Thickness(0, 0, 0, 8),
    }, name);

    /// <summary>The per-page "Advanced" section: collapsed card that holds the page's power options.</summary>
    public static CardExpander Advanced(params UIElement[] content)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        foreach (var c in content) sp.Children.Add(c);
        return Named(new CardExpander { Header = new TextBlock { Text = L.T("Advanced"), Style = S("HalexCardTitle") }, Content = sp, Margin = new Thickness(0, 16, 0, 0), Icon = new SymbolIcon(SymbolRegular.Wrench24) }, "Advanced");
    }

    /// <summary>Collapsed card with a title and description; keeps long lists out of the way until wanted.</summary>
    public static CardExpander Expander(string title, string desc, SymbolRegular icon, UIElement content) =>
        Named(new CardExpander { Header = Texts(title, desc), Content = content, Margin = new Thickness(0, 8, 0, 0), Icon = new SymbolIcon(icon) }, title, desc);

    public static Brush Dimmed => R("TextFillColorSecondaryBrush");
    public static Brush Accent => R("AccentFillColorDefaultBrush");

    public static void Open(string folderOrUrl)
    {
        if (!folderOrUrl.StartsWith("https://", StringComparison.Ordinal)) Directory.CreateDirectory(folderOrUrl);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folderOrUrl) { UseShellExecute = true })?.Dispose();
    }

    // ---- dialogs ----
    public static void Info(string text, string title = "Halex") => DialogWindow.Show(L.T(title), L.T(text), L.T("OK"), null);
    public static bool Confirm(string text, string ok = "Continue") => DialogWindow.Show("Halex", L.T(text), L.T(ok), L.T("Cancel"));
}
