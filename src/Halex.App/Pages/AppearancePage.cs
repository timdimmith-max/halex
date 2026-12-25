using System.Windows.Controls;
using Wpf.Ui.Controls;

namespace Halex.App;

internal sealed class AppearancePage : UserControl
{
    public AppearancePage(AppHost h, Leader leader)
    {
        Content = Ui.Page("Appearance", "Configure how Halex looks and where it lives while you play.", out var b);
        var g = h.Settings.General;
        b.Children.Add(Ui.Section("Theme"));
        b.Children.Add(Ui.Choice("Theme", "Dark, light, or follow Windows.", ["dark", "light", "system"], g.Theme, v => { g.Theme = v; h.SaveSettings(); Appearance.Apply(g); }));
        b.Children.Add(Ui.Choice("Accent colour", "Halex orange, or your Windows accent colour.", ["orange", "system"], g.Accent, v => { g.Accent = v; h.SaveSettings(); Appearance.Apply(g); }));
        b.Children.Add(Ui.Choice("Language", "Translations may contain mistakes; anything missing stays in English.", [.. L.Languages.Select(x => x.Name)], L.Languages.FirstOrDefault(x => x.Code == g.Language).Name ?? "English",
            v => { g.Language = L.Languages.First(x => x.Name == v).Code; h.SaveSettings(); L.Load(g.Language); leader.Reopen("Appearance"); }));
        b.Children.Add(Ui.Section("Tray icon"));
        b.Children.Add(Ui.Toggle("Close to tray", "Closing the window keeps Halex in the system tray instead of quitting. Off by default.", g.CloseToTray, v => { g.CloseToTray = v; h.SaveSettings(); leader.RefreshTray(); }));
        b.Children.Add(Ui.Toggle("Show tray icon while Roblox is running", "Lets you reopen Halex or close Roblox from the tray. Keeps Halex running quietly while you play (about 18 MB).", g.TrayWhilePlaying, v => { g.TrayWhilePlaying = v; h.SaveSettings(); leader.RefreshTray(); }));
    }
}
