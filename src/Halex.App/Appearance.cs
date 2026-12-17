using System.Windows.Media;
using Halex.Config;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace Halex.App;

/// <summary>Applies Fluent theme + Halex's orange accent app-wide. Called once at startup and whenever the user changes appearance.</summary>
internal static class Appearance
{
    public static readonly Color Orange = Color.FromRgb(0xFF, 0x6A, 0x00);

    public static void Apply(GeneralS g)
    {
        var theme = g.Theme switch { "light" => ApplicationTheme.Light, "system" => ApplicationThemeManager.GetSystemTheme() is SystemTheme.Light ? ApplicationTheme.Light : ApplicationTheme.Dark, _ => ApplicationTheme.Dark };
        ApplicationThemeManager.Apply(theme, WindowBackdropType.Mica, updateAccent: false);
        if (g.Accent == "system") ApplicationAccentColorManager.ApplySystemAccent();
        else ApplicationAccentColorManager.Apply(Orange, theme, systemGlassColor: false);
    }
}
