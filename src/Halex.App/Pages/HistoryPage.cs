using System.Text;
using System.Windows.Controls;
using Halex.Integrations;
using Wpf.Ui.Controls;

namespace Halex.App;

internal sealed class HistoryPage : UserControl
{
    private readonly AppHost _h; private readonly Leader _leader; private readonly SessionHistory _hist;

    public HistoryPage(AppHost h, Leader leader)
    {
        _h = h; _leader = leader;
        _hist = new SessionHistory(Path.Combine(h.Paths.Config, "sessions.jsonl"), h.Settings.Integrations.SessionHistory.MaxEntries);
        Build();
    }

    private static string Time(double seconds) => seconds < 3600 ? $"{seconds / 60:0} min" : $"{seconds / 3600:0.0} h";
    private static string Game(SessionRecord r) => r.GameName ?? $"Place {r.PlaceId}";

    private void Build()
    {
        Content = Ui.Page("Play History", "Games you've played through Halex. Stored only on this PC; server ids are hashed and no IP addresses are kept.", out var b);
        var i = _h.Settings.Integrations.SessionHistory;
        b.Children.Add(Ui.Toggle("Keep a play history", "Keeps Halex running quietly while you play.", i.Enabled, v => { i.Enabled = v; _h.SaveSettings(); }));

        var all = _hist.ReadAll();
        b.Children.Add(Ui.Section("Most played"));
        var games = all.Where(r => r.PlaceId is not null).GroupBy(r => r.PlaceId!.Value)
            .Select(g => (Place: g.Key, Name: Game(g.LastOrDefault(r => r.GameName is not null) ?? g.Last()), Seconds: g.Sum(r => (double)r.DurationSec), Count: g.Count(), Last: g.Max(r => r.Start)))
            .OrderByDescending(g => g.Seconds).Take(10).ToList();
        if (games.Count == 0) b.Children.Add(Ui.Note("No sessions recorded yet."));
        foreach (var g in games)
            b.Children.Add(Ui.Action(g.Name, $"{Time(g.Seconds)}  ·  {g.Count}×  ·  {g.Last.ToLocalTime():d}", "Play again", () => _ = _leader.RunLaunch($"roblox://experiences/start?placeId={g.Place}", false), false, SymbolRegular.Play24));

        if (all.Count > 0) b.Children.Add(Ui.Section("Recent"));
        foreach (var r in all.TakeLast(15).Reverse())
            b.Children.Add(Ui.Note($"{r.Start.ToLocalTime():g}   {Game(r)}   {Time(r.DurationSec)}" + (r.Region is null ? "" : $"   {r.Region}") + (r.Exit == "crash" ? "   " + L.T("crashed") : "")));

        b.Children.Add(Ui.Advanced(
            Ui.Number("History entries to keep", "10–5000.", i.MaxEntries, 10, 5000, v => { i.MaxEntries = (int)v; _h.SaveSettings(); }, 10),
            Ui.Buttons("Export or clear", null, ("Export CSV…", ExportCsv, false), ("Clear history", () =>
            {
                if (!Ui.Confirm("Delete your whole play history? This can't be undone.", "Clear history")) return;
                _hist.Clear(); Build();
            }, false))));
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
