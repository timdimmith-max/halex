using System.Text.Json;
using System.Text.RegularExpressions;
using Halex.Config;

namespace Halex.Core;

/// <summary>
/// Does this flag exist in the installed Roblox build? Roblox registers every flag as a prefix-less ASCII name inside the client
/// binary, so a read-only scan of RobloxPlayerBeta.exe/.dll answers offline and per version (stale-flag detection).
/// "Exists" is not "honored": Roblox may still ignore flags that aren't on its allowlist. Never reads a running process.
/// </summary>
public sealed partial class ClientFlagIndex(string cacheDir)
{
    private static readonly string[] Binaries = ["RobloxPlayerBeta.exe", "RobloxPlayerBeta.dll"];

    [GeneratedRegex("^(?:DFFlag|SFFlag|FFlag|DFInt|FInt|DFLog|FLog|DFString|FString)(?<n>[A-Za-z0-9_]{3,})$")]
    private static partial Regex Prefixed();

    public static string? BaseName(string flag) => Prefixed().Match(flag) is { Success: true } m ? m.Groups["n"].Value : null;

    /// <returns>flag → present in this build. Flags with an unrecognisable prefix are reported absent.</returns>
    public IReadOnlyDictionary<string, bool> Check(string versionDir, string guid, IEnumerable<string> flags)
    {
        var cacheFile = Path.Combine(cacheDir, $"flagcheck-{guid}.json");
        Dictionary<string, bool> known = [];
        try { if (File.Exists(cacheFile)) known = JsonSerializer.Deserialize<Dictionary<string, bool>>(File.ReadAllText(cacheFile)) ?? []; } catch (JsonException) { }

        var result = new Dictionary<string, bool>(StringComparer.Ordinal);
        var todo = new Dictionary<string, string>(); // flag → base name
        foreach (var f in flags.Distinct())
        {
            if (known.TryGetValue(f, out var v)) { result[f] = v; continue; }
            if (BaseName(f) is { } b) todo[f] = b; else result[f] = false;
        }
        if (todo.Count == 0) return result;

        var files = Binaries.Select(b => Path.Combine(versionDir, b)).Where(File.Exists).ToArray();
        if (files.Length == 0) { foreach (var f in todo.Keys) result[f] = false; return result; } // can't tell: don't cache
        var found = Scan(files, todo.Values.Distinct().ToArray());
        foreach (var (flag, b) in todo) { result[flag] = found.Contains(b); known[flag] = result[flag]; }
        ConfigStore<Settings>.WriteAtomic(cacheFile, JsonSerializer.Serialize(known));
        return result;
    }

    private static bool IsId(byte b) => b is (>= (byte)'0' and <= (byte)'9') or (>= (byte)'A' and <= (byte)'Z') or (>= (byte)'a' and <= (byte)'z') or (byte)'_';

    /// <summary>Streamed search with overlap so names spanning a chunk edge are found; boundaries must be non-identifier bytes (so "Foo" doesn't match "FooBar").</summary>
    public static HashSet<string> Scan(string[] files, string[] names)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        var needles = names.Select(n => (Name: n, Bytes: System.Text.Encoding.ASCII.GetBytes(n))).ToArray();
        const int chunk = 8 << 20; int overlap = needles.Max(n => n.Bytes.Length) + 2;
        var buf = new byte[chunk + overlap];
        foreach (var file in files)
        {
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
            var carry = 0; int n;
            while ((n = fs.Read(buf, carry, chunk)) > 0)
            {
                var len = carry + n; var span = buf.AsSpan(0, len);
                foreach (var (name, bytes) in needles)
                {
                    if (found.Contains(name)) continue;
                    for (var from = 0; from < len;)
                    {
                        var i = span[from..].IndexOf(bytes); if (i < 0) break;
                        var at = from + i; var end = at + bytes.Length;
                        var before = at == 0 || !IsId(span[at - 1]); var after = end >= len || !IsId(span[end]);
                        if (before && after) { found.Add(name); break; }
                        from = at + 1;
                    }
                }
                carry = Math.Min(overlap, len);
                span[(len - carry)..len].CopyTo(buf);
            }
        }
        return found;
    }
}
