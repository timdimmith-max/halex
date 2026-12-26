using System.Reflection;
using System.Text.Json;

namespace Halex.App;

/// <summary>
/// Translations. The English text itself is the key, so untranslated text simply stays English.
/// To add a language: copy Lang/es.json, translate the right-hand sides, add it to <see cref="Languages"/>.
/// </summary>
internal static class L
{
    public static readonly (string Code, string Name)[] Languages = [("en-US", "English"), ("es", "Español"), ("fr", "Français"), ("pt-BR", "Português (Brasil)")];
    private static Dictionary<string, string> _map = [];

    public static void Load(string code) => _map = Read(code);

    public static Dictionary<string, string> Read(string code)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream($"Halex.App.Lang.{code}.json");
        return s is null ? [] : JsonSerializer.Deserialize<Dictionary<string, string>>(s) ?? [];
    }

    public static string T(string s) => _map.GetValueOrDefault(s, s);
}
