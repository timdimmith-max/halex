using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Halex.Integrations;
using Wpf.Ui.Controls;
using Button = System.Windows.Controls.Button;

namespace Halex.App;

/// <summary>Your games as tiles with icon and live player count, like Roblox's own home page, plus a list of recent sessions.</summary>
internal sealed class HistoryPage : UserControl
{
    private sealed record Game(string Name, long? Universe, long Place, double Seconds, DateTime Last);

    private readonly AppHost _h; private readonly Leader _leader; private readonly SessionHistory _hist; private readonly GameLibrary _games;
    private readonly Dictionary<long, TextBlock> _counts = [];
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(1) };
    private IReadOnlyDictionary<long, long> _playing = new Dictionary<long, long>();
    private CancellationTokenSource? _cts;
    private WrapPanel _tiles = new(); private StackPanel _recent = new();
    private bool _byTime;

    public HistoryPage(AppHost h, Leader leader, GameLibrary? games = null)
    {
        _h = h; _leader = leader;
        _hist = new SessionHistory(Path.Combine(h.Paths.Config, "sessions.jsonl"), h.Settings.Integrations.SessionHistory.MaxEntries);
        _games = games ?? new GameLibrary(new RobloxWebClient(h.Http, gapSeconds: 0.2), Path.Combine(h.Paths.Cache, "Games"));
        Build(); Motion.EnterEach(_tiles.Children.Cast<UIElement>());
        _timer.Tick += async (_, _) => { if (IsVisible) await RefreshAsync(); };
        // only while the page is on screen: settings search builds every page without showing it
        Loaded += async (_, _) => { _cts = new(); _timer.Start(); await RefreshAsync(); };
        Unloaded += (_, _) => { _timer.Stop(); _cts?.Cancel(); };
    }

    private static string Time(double seconds) => seconds < 3600 ? $"{seconds / 60:0} min" : $"{seconds / 3600:0.0} h";
    private long? Universe(SessionRecord r) => r.PlaceId is { } p ? _games.UniverseOf(p) : null;
    private string GameName(SessionRecord r) => (Universe(r) is { } u ? _games.Game(u)?.Name : null) ?? r.GameName ?? $"Place {r.PlaceId}";

    /// <summary>1234 → 1.2K, like Roblox: always rounded down.</summary>
    internal static string Short(long n)
    {
        static string F(double v, string unit) => (v < 100 ? Math.Floor(v * 10) / 10 : Math.Floor(v)).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + unit;
        return n < 1000 ? n.ToString() : n < 1_000_000 ? F(n / 1e3, "K") : F(n / 1e6, "M");
    }

    /// <summary>One tile per game: the places inside one game share its icon and name.</summary>
    private List<Game> Games(IEnumerable<SessionRecord> all) => [.. all.Where(r => r.PlaceId is not null).GroupBy(r => Universe(r) ?? -r.PlaceId!.Value).Select(g =>
    {
        var last = g.MaxBy(r => r.Start)!; var u = Universe(last);
        return new Game(GameName(g.LastOrDefault(r => r.GameName is not null) ?? last), u, (u is { } x ? _games.Game(x)?.RootPlaceId : null) ?? last.PlaceId!.Value, g.Sum(r => (double)r.DurationSec), last.Start);
    })];

    private void Build()
    {
        Content = Ui.Page("Play History", "Games you've played through Halex. Stored only on this PC; server ids are hashed and no IP addresses are kept.", out var b);
        var i = _h.Settings.Integrations.SessionHistory;
        b.Children.Add(Ui.Toggle("Keep a play history", "Keeps Halex running quietly while you play.", i.Enabled, v => { i.Enabled = v; _h.SaveSettings(); }));

        b.Children.Add(Ui.Section("Games"));
        b.Children.Add(Ui.Row(Ui.Btn("Continue playing", () => Sort(false), !_byTime), Ui.Btn("Most played", () => Sort(true), _byTime)));
        if (!_h.Settings.Integrations.GameInfoLookup.Enabled) b.Children.Add(Ui.Note("Turn on \"Look up game info\" in Integrations to see icons and player counts."));
        _tiles = new() { Margin = new Thickness(0, 4, 0, 0) }; b.Children.Add(_tiles);
        _recent = new(); b.Children.Add(_recent);
        Render();

        b.Children.Add(Ui.Advanced(
            Ui.Number("History entries to keep", "10–5000.", i.MaxEntries, 10, 5000, v => { i.MaxEntries = (int)v; _h.SaveSettings(); }, 10),
            Ui.Buttons("Export or clear", null, ("Export CSV…", ExportCsv, false), ("Clear history", () =>
            {
                if (!Ui.Confirm("Delete your whole play history? This can't be undone.", "Clear history")) return;
                _cts?.Cancel(); _cts = new(); _hist.Clear(); _games.Clear(); Build();
            }, false))));
    }

    private void Sort(bool byTime) { _byTime = byTime; Build(); Motion.EnterEach(_tiles.Children.Cast<UIElement>()); }

    private void Render()
    {
        var all = _hist.ReadAll(); var games = Games(all); _tiles.Children.Clear(); _recent.Children.Clear(); _counts.Clear();
        if (games.Count == 0) _tiles.Children.Add(Ui.Note("No sessions recorded yet."));
        foreach (var g in (_byTime ? games.OrderByDescending(g => g.Seconds) : games.OrderByDescending(g => g.Last)).Take(12)) _tiles.Children.Add(Tile(g));
        ShowCounts();

        if (all.Count > 0) _recent.Children.Add(Ui.Section("Recent"));
        foreach (var r in all.TakeLast(15).Reverse())
        {
            var icon = Icon(Universe(r), 40, 6); icon.Margin = new Thickness(0, 0, 14, 0);
            var card = Ui.Card(GameName(r), $"{r.Start.ToLocalTime():g}  ·  {Time(r.DurationSec)}" + (r.Region is null ? "" : $"  ·  {r.Region}") + (r.Exit == "crash" ? "  ·  " + L.T("crashed") : ""));
            var row = new DockPanel(); var text = card.Child; card.Child = row; row.Children.Add(icon); row.Children.Add(text);
            card.Padding = new Thickness(10, 8, 16, 8); card.Margin = new Thickness(0, 0, 0, 6); card.Tag = null; // a session isn't a setting: keep it out of settings search
            _recent.Children.Add(card);
        }
    }

    private Border Icon(long? universe, double size, double radius)
    {
        var b = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(radius), Background = (Brush)Application.Current.Resources["ControlFillColorSecondaryBrush"] };
        if (universe is { } u && ModsPage.Decode(_games.IconFile(u), 256) is { } img) b.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill };
        else b.Child = new SymbolIcon(SymbolRegular.Games24) { FontSize = size / 3, Foreground = Ui.Dimmed, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        return b;
    }

    private Button Tile(Game g)
    {
        const double W = 150;
        var play = new Border { CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(Color.FromArgb(0x80, 0, 0, 0)), Opacity = 0,
            Child = new Border { Width = 52, Height = 52, CornerRadius = new CornerRadius(26), Background = Ui.Accent, Child = new SymbolIcon(SymbolRegular.Play24) { FontSize = 24, Filled = true, Foreground = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } } };
        var pic = new Grid(); pic.Children.Add(Icon(g.Universe, W, 10)); pic.Children.Add(play);

        var count = new TextBlock { FontSize = 12, Foreground = Ui.Dimmed, VerticalAlignment = VerticalAlignment.Center }; if (g.Universe is { } u) _counts[u] = count;
        var people = new StackPanel { Orientation = Orientation.Horizontal, Visibility = Visibility.Hidden, ToolTip = L.T("Playing now") };
        people.Children.Add(new SymbolIcon(SymbolRegular.Person24) { FontSize = 13, Foreground = Ui.Dimmed, Margin = new Thickness(0, 0, 3, 0) }); people.Children.Add(count);
        var line = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
        var time = new TextBlock { Text = Time(g.Seconds), FontSize = 12, Foreground = Ui.Dimmed, ToolTip = L.T("Your time in this game") }; DockPanel.SetDock(time, Dock.Right); line.Children.Add(time); line.Children.Add(people);

        var sp = new StackPanel { Width = W }; sp.Children.Add(pic);
        sp.Children.Add(new TextBlock { Text = g.Name, FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, LineHeight = 18, Height = 36, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Margin = new Thickness(0, 8, 0, 0), Foreground = (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"] });
        sp.Children.Add(line);

        var b = new Button { Style = (Style)Application.Current.Resources["HalexTile"], Content = sp, ToolTip = g.Name };
        System.Windows.Automation.AutomationProperties.SetName(b, L.T("Play again") + ": " + g.Name);
        void Hover() => Motion.Fade(play, b.IsMouseOver || b.IsKeyboardFocused ? 1 : 0);
        b.MouseEnter += (_, _) => Hover(); b.MouseLeave += (_, _) => Hover(); b.GotKeyboardFocus += (_, _) => Hover(); b.LostKeyboardFocus += (_, _) => Hover();
        b.Click += (_, _) => _ = _leader.RunLaunch($"roblox://experiences/start?placeId={g.Place}", false);
        return b;
    }

    /// <summary>Missing icons and names first, then once a minute only the numbers.</summary>
    internal async Task RefreshAsync()
    {
        if (!_h.Settings.Integrations.GameInfoLookup.Enabled || _cts is not { } cts) return;
        try
        {
            var places = _hist.ReadAll().Reverse().Select(r => r.PlaceId).OfType<long>().Distinct().Take(50).ToList(); if (places.Count == 0) return;
            string Known() => string.Join(',', places.Select(p => _games.UniverseOf(p) is { } u ? $"{u}{_games.Game(u)?.Name}{File.GetLastWriteTimeUtc(_games.IconFile(u)).Ticks}" : ""));
            var before = Known(); var now = await _games.RefreshAsync(places, cts.Token);
            if (cts.IsCancellationRequested) return;
            _playing = now; if (Known() != before) Render(); else ShowCounts();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Serilog.Log.Warning(e, "game info"); }
    }

    private void ShowCounts()
    {
        foreach (var (u, t) in _counts)
        {
            var known = _playing.TryGetValue(u, out var n); t.Text = known ? Short(n) : "";
            ((UIElement)t.Parent).Visibility = known ? Visibility.Visible : Visibility.Hidden; // unknown is not zero
        }
    }

    private void ExportCsv()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { FileName = "halex-history.csv", Filter = "CSV|*.csv" }; if (dlg.ShowDialog() != true) return;
        var sb = new StringBuilder("start,end,placeId,game,minutes,exit,region\n");
        foreach (var r in _hist.ReadAll()) sb.AppendLine($"{r.Start:o},{r.End:o},{r.PlaceId},{Csv(r.GameName)},{r.DurationSec / 60},{r.Exit},{Csv(r.Region)}");
        File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true)); // BOM: Excel shows non-English names correctly
    }

    /// <summary>Game names are chosen by strangers: quote them, and stop spreadsheets from running one that looks like a formula.</summary>
    internal static string Csv(string? s)
    {
        s ??= ""; if (s.Length > 0 && "=+-@\t\r".Contains(s[0])) s = "'" + s;
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    }
}
