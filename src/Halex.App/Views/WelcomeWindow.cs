using System.Windows;
using System.Windows.Controls;
using Halex.Config;
using Wpf.Ui.Controls;

namespace Halex.App;

/// <summary>Shown once, on the first start: the four choices that matter, all changeable later in Settings. Nothing is applied until Done.</summary>
internal sealed class WelcomeWindow : FluentWindow
{
    public WelcomeWindow(AppHost h, Leader leader, string? bloxstrapDir = null)
    {
        Title = L.T("Welcome to Halex"); Width = 620; Height = 620; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ExtendsContentIntoTitleBar = true; WindowBackdropType = WindowBackdropType.Mica; ShowInTaskbar = false;

        var links = RegistryService.Schemes.Select(h.Registry.Status).Any(s => s.State != HandlerState.Registered);
        bool takeLinks = true, discord = h.Settings.Integrations.DiscordRpc.Enabled, history = h.Settings.Integrations.SessionHistory.Enabled, import = true;
        EnginePreset? preset = null; var found = BloxstrapImport.Scan(bloxstrapDir ?? BloxstrapImport.DefaultDir);

        var page = Ui.Page("Welcome to Halex", "Pick what you want. You can change all of this later in Settings.", out var b);
        if (links) b.Children.Add(Ui.Toggle("Open Roblox links with Halex", "Join buttons on roblox.com start here. Your current launcher is remembered and can be restored.", takeLinks, v => takeLinks = v));
        if (found is not null) b.Children.Add(Ui.Toggle("Copy my setup from Bloxstrap", $"{found.Flags.Count} FastFlags, {found.ModFiles.Count} mod files. Bloxstrap itself isn't changed.", import, v => import = v));
        b.Children.Add(Ui.Choice("Graphics", "Start from a performance preset, or leave Roblox as it is.", ["Roblox defaults", .. EngineCompiler.Presets.Select(p => p.Name)], "Roblox defaults", v => preset = EngineCompiler.Presets.FirstOrDefault(p => p.Name == v)));
        b.Children.Add(Ui.Toggle("Show game activity", "The Roblox game you're playing will be shown on your Discord profile. Needs the Discord desktop app running.", discord, v => discord = v));
        b.Children.Add(Ui.Toggle("Keep a play history", "Keeps Halex running quietly while you play.", history, v => history = v));

        var done = Ui.Btn("Done", () =>
        {
            h.Settings.Integrations.DiscordRpc.Enabled = discord; h.Settings.Integrations.SessionHistory.Enabled = history; h.SaveSettings();
            if (preset is not null) { h.Flags.Engine = EngineCompiler.Clone(preset.Settings); h.SaveFlags(); }
            try
            {
                if (found is not null && import) BloxstrapImport.Apply(found, h);
                if (links && takeLinks) h.RegisterAll();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Serilog.Log.Warning(e, "first-run setup incomplete"); Ui.Info(L.T("Some of it couldn't be set up:") + " " + e.Message); }
            h.State.FirstRunCompletedAt = DateTime.UtcNow.ToString("o"); h.SaveState();
            leader.NotifyChanged(); Close();
        }, true);
        done.MinWidth = 120; done.HorizontalAlignment = HorizontalAlignment.Right; done.Margin = new Thickness(0, 8, 24, 20); done.IsDefault = true;

        var g = new Grid();
        g.RowDefinitions.Add(new() { Height = GridLength.Auto }); g.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) }); g.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var bar = new TitleBar { Title = "Halex", ShowMinimize = false, ShowMaximize = false }; page.Margin = new Thickness(24, 4, 0, 0);
        Grid.SetRow(page, 1); Grid.SetRow(done, 2); g.Children.Add(bar); g.Children.Add(page); g.Children.Add(done);
        Content = g;
    }
}
