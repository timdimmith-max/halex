using System.Text.RegularExpressions;

namespace Halex.Core;

/// <summary>Only place that knows the on-disk layout (ARCHITECTURE §3).</summary>
public sealed partial class Paths(string root)
{
    public static Paths Default { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Halex"));

    public string Root { get; } = root;
    public string App => Path.Combine(Root, "App");
    public string Config => Path.Combine(Root, "Config");
    public string Versions => Path.Combine(Root, "Versions");
    public string Mods => Path.Combine(Root, "Mods");
    public string Cache => Path.Combine(Root, "Cache");
    public string Logs => Path.Combine(Root, "Logs");
    public string Temp => Path.Combine(Root, "Temp");

    /// <summary>Version dir for a guid; rejects anything but version-&lt;16 hex&gt; so a hostile value can't escape Versions.</summary>
    public string Version(string guid) =>
        VersionGuid().IsMatch(guid) ? Path.Combine(Versions, guid)
            : throw new ArgumentException("bad version guid", nameof(guid));

    [GeneratedRegex("^version-[0-9a-f]{16}$")]
    private static partial Regex VersionGuid();
}
