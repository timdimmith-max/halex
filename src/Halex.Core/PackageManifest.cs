using System.Text.RegularExpressions;

namespace Halex.Core;

public sealed record PackageRecord(string Name, string Md5, long PackedSize, long Size);

/// <summary>rbxPkgManifest.txt: "v0" then 4-line records (name, md5, packed, unpacked). Total parser: only throws ManifestFormatException.</summary>
public static partial class PackageManifest
{
    public const int MaxRecords = 512;
    public const long MaxTotalBytes = 4L << 30;

    [GeneratedRegex("^[0-9a-f]{32}$")] private static partial Regex Md5Rx();
    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,128}$")] private static partial Regex NameRx();

    public static IReadOnlyList<PackageRecord> Parse(string text)
    {
        var lines = text.Replace("\r", "").Split('\n').ToList();
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        if (lines.Count == 0 || lines[0] != "v0") throw new ManifestFormatException("missing 'v0' header");
        if ((lines.Count - 1) % 4 != 0) throw new ManifestFormatException("record count not a multiple of 4 lines");
        if ((lines.Count - 1) / 4 > MaxRecords) throw new ManifestFormatException("too many records");

        var res = new List<PackageRecord>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        for (var i = 1; i < lines.Count; i += 4)
        {
            var (name, md5) = (lines[i], lines[i + 1].ToLowerInvariant());
            if (!NameRx().IsMatch(name) || name.Contains("..")) throw new ManifestFormatException($"bad name '{name}'");
            if (!Md5Rx().IsMatch(md5)) throw new ManifestFormatException($"bad md5 for {name}");
            if (!long.TryParse(lines[i + 2], out var packed) || packed < 0 || !long.TryParse(lines[i + 3], out var size) || size < 0)
                throw new ManifestFormatException($"bad sizes for {name}");
            if (!seen.Add(name)) throw new ManifestFormatException($"duplicate {name}");
            total = checked(total + packed + size);
            if (total > MaxTotalBytes) throw new ManifestFormatException("declared size too large");
            res.Add(new(name, md5, packed, size));
        }
        return res;
    }
}

/// <summary>zip name -> subdir under the version dir. Unknown names fail closed. Verified against the live manifest 2026-12-17.</summary>
public static class PackageMap
{
    private static readonly Dictionary<string, string> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["RobloxApp.zip"] = "",
        ["WebView2.zip"] = "",
        ["WebView2RuntimeInstaller.zip"] = @"WebView2RuntimeInstaller",
        ["shaders.zip"] = "shaders",
        ["ssl.zip"] = "ssl",
        ["content-configs.zip"] = @"content\configs",
        ["content-fonts.zip"] = @"content\fonts",
        ["content-sky.zip"] = @"content\sky",
        ["content-sounds.zip"] = @"content\sounds",
        ["content-textures2.zip"] = @"content\textures",
        ["content-models.zip"] = @"content\models",
        ["content-avatar.zip"] = @"content\avatar",
        ["content-textures3.zip"] = @"PlatformContent\pc\textures",
        ["content-terrain.zip"] = @"PlatformContent\pc\terrain",
        ["content-platform-fonts.zip"] = @"PlatformContent\pc\fonts",
        ["content-platform-dictionaries.zip"] = @"PlatformContent\pc\shared_compression_dictionaries",
        ["extracontent-places.zip"] = @"ExtraContent\places",
        ["extracontent-luapackages.zip"] = @"ExtraContent\LuaPackages",
        ["extracontent-translations.zip"] = @"ExtraContent\translations",
        ["extracontent-models.zip"] = @"ExtraContent\models",
        ["extracontent-textures.zip"] = @"ExtraContent\textures",
    };

    /// <summary>The manifest's last record is the installer exe: not a package, never extracted or run.</summary>
    public static bool IsIgnored(string name) => name.Equals("RobloxPlayerInstaller.exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>A destination from the signed notice may only be a plain folder path below the version folder.</summary>
    public static bool SafeDestination(string d) => Regex.IsMatch(d, @"^([A-Za-z0-9_-]{1,64}(\\[A-Za-z0-9_-]{1,64}){0,5})?$");

    /// <param name="extra">packages this build doesn't know yet; can never redirect a known one</param>
    public static string Resolve(string name, IReadOnlyDictionary<string, string>? extra = null) =>
        Map.TryGetValue(name, out var d) ? d
        : extra is not null && extra.TryGetValue(name, out var o) && SafeDestination(o) ? o
        : throw new UnknownPackageException(name);
}
