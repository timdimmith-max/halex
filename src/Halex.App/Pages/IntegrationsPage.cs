using System.Text;
using System.Windows.Controls;
using Halex.Integrations;
using Wpf.Ui.Controls;

namespace Halex.App;

internal sealed class IntegrationsPage : UserControl
{
    public IntegrationsPage(AppHost h)
    {
        Content = Ui.Page("Integrations", "Configure additional functionality to go alongside Roblox. Halex reads Roblox's own log files and never touches the game process.", out var b);
        var i = h.Settings.Integrations; void Save() => h.SaveSettings();

        b.Children.Add(Ui.Section("Activity tracking"));
        b.Children.Add(Ui.Toggle("Look up game info", "Shows the name and icon of the game you're in, using Roblox's public web APIs.", i.GameInfoLookup.Enabled, v => { i.GameInfoLookup.Enabled = v; Save(); }));
        b.Children.Add(Ui.Toggle("Query server location", "When in-game, finds where your server is located. Sends only the server's IP address to ipinfo.io.", i.ServerRegionLookup.Enabled, v => { i.ServerRegionLookup.Enabled = v; Save(); }));
        b.Children.Add(Ui.Toggle("Keep a play history", "A local list of games you've played (server ids are hashed, no IP addresses are stored). Keeps Halex running quietly while you play.", i.SessionHistory.Enabled, v => { i.SessionHistory.Enabled = v; Save(); }));
        var hist = new SessionHistory(Path.Combine(h.Paths.Config, "sessions.jsonl"), i.SessionHistory.MaxEntries);
        var list = new StackPanel();
        void Show() { list.Children.Clear(); var rows = hist.ReadAll().TakeLast(8).Reverse().ToList(); if (rows.Count == 0) list.Children.Add(Ui.Note("No sessions recorded yet.")); foreach (var r in rows) list.Children.Add(Ui.Note($"{r.Start.ToLocalTime():yyyy-MM-dd HH:mm}   {r.GameName ?? ("place " + r.PlaceId)}   {r.DurationSec / 60} min   {r.Exit}")); }
        Show(); b.Children.Add(list);

        b.Children.Add(Ui.Section("Discord Rich Presence"));
        if (!PresenceService.Available(AppHost.DiscordAppId)) b.Children.Add(Ui.Warn("Not active in this build: no Discord application id has been configured yet."));
        b.Children.Add(Ui.Toggle("Show game activity", "The Roblox game you're playing will be shown on your Discord profile. Needs the Discord desktop app running.", i.DiscordRpc.Enabled, v => { i.DiscordRpc.Enabled = v; Save(); }));
        b.Children.Add(Ui.Toggle("Hide private servers", "Shows a generic \"Playing Roblox\" instead of the game name when you're in a private server.", i.DiscordRpc.HidePrivateServers, v => { i.DiscordRpc.HidePrivateServers = v; Save(); }));

        b.Children.Add(Ui.Section("Multiple Roblox instances"));
        b.Children.Add(Ui.Toggle("Allow more than one Roblox window", "Roblox may restrict this at any time and could treat it as a Terms-of-Service issue. Halex must stay running while extra windows are open.", i.MultiInstance.Enabled, on =>
        {
            if (on && !Ui.Confirm("Roblox may restrict this at any time and could treat it as a Terms-of-Service issue.\n\nHalex does not modify the game; it only holds the single-instance lock itself and must stay running while extra windows are open.\n\nUse at your own risk.", "Enable")) { Content = new IntegrationsPage(h).Content; return; }
            i.MultiInstance.Enabled = on; i.MultiInstance.AcknowledgedAt = on ? DateTime.UtcNow.ToString("o") : null; Save();
        }));

        var d = i.DiscordRpc;
        b.Children.Add(Ui.Advanced(
            Ui.Toggle("Show game name on Discord", null, d.ShowGameName, v => { d.ShowGameName = v; Save(); }),
            Ui.Toggle("Show a Join button on Discord", "Shares the server instance with your Discord friends.", d.ShowJoinButton, v => { d.ShowJoinButton = v; Save(); }),
            Ui.Toggle("Show server region on Discord", null, d.ShowServerRegion, v => { d.ShowServerRegion = v; Save(); }),
            Ui.Number("History entries to keep", "10–5000.", i.SessionHistory.MaxEntries, 10, 5000, v => { i.SessionHistory.MaxEntries = (int)v; Save(); }, 10),
            Ui.Buttons("Play history", "Export what's recorded, or clear it.",
                ("Export CSV…", () =>
                {
                    var dlg = new Microsoft.Win32.SaveFileDialog { FileName = "halex-history.csv", Filter = "CSV|*.csv" }; if (dlg.ShowDialog() != true) return;
                    var sb = new StringBuilder("start,end,placeId,game,minutes,exit,region\n");
                    foreach (var r in hist.ReadAll()) sb.AppendLine($"{r.Start:o},{r.End:o},{r.PlaceId},\"{(r.GameName ?? "").Replace("\"", "\"\"")}\",{r.DurationSec / 60},{r.Exit},\"{r.Region}\"");
                    File.WriteAllText(dlg.FileName, sb.ToString());
                }, false), ("Clear history", () => { hist.Clear(); Show(); }, false)),
            Ui.Card("Privacy", "Hosts Halex may contact for these features: apis, games and thumbnails.roblox.com (game info), ipinfo.io (only if server location is on), and Discord's local pipe (presence). Nothing else.")));
    }
}
