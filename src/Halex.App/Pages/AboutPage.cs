using System.Windows;
using System.Windows.Controls;
using Halex.Core;
using Wpf.Ui.Controls;

namespace Halex.App;

internal sealed class AboutPage : UserControl
{
    public AboutPage(AppHost h)
    {
        Content = Ui.Page("About", null, out var b);
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 16) };
        head.Children.Add(new System.Windows.Controls.Image { Source = Ui.Logo, Width = 72, Height = 72, Margin = new Thickness(0, 0, 18, 0) });
        var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        t.Children.Add(new TextBlock { Text = "Halex", FontSize = 32, FontWeight = FontWeights.SemiBold });
        t.Children.Add(new TextBlock { Text = $"Version {AppHost.Version}", Foreground = Ui.Dimmed });
        head.Children.Add(t); b.Children.Add(head);
        b.Children.Add(Ui.Card("An open-source Roblox bootstrapper", "Installs and updates the Roblox Player, launches it from join links, and adds optional FastFlags, content mods, Discord presence and play history."));
        b.Children.Add(Ui.Action("Source code & releases", $"github.com/{Release.Repo}", "Open GitHub", () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo($"https://github.com/{Release.Repo}") { UseShellExecute = true })?.Dispose(), false, SymbolRegular.Open24));
        b.Children.Add(Ui.Card("Not affiliated with Roblox", "Halex is an unofficial third-party launcher. It does not modify the Roblox client's code or memory, inject code, or access your account credentials. FastFlags, mods and multi-instance may be restricted by Roblox at any time and may carry account risk."));
    }
}
