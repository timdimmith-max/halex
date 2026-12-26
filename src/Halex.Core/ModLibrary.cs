using System.Net.Http;
using System.Text.Json;
using Halex.Config;

namespace Halex.Core;

public sealed record LibraryFile(string Path, string Url, string Sha256);
public sealed record LibraryMod(string Id, string Name, string Description, string Source, IReadOnlyList<LibraryFile> Files);

/// <summary>Ready-made mods. The current list (with a hash per file) comes from the Halex repo, so new mods need no new release; the copy inside Halex is used offline.</summary>
public static partial class ModLibrary
{
    private const int MaxBytes = 20 << 20;

    public static IReadOnlyList<LibraryMod> All { get; private set; } = Load();

    [System.Text.RegularExpressions.GeneratedRegex("^library-[a-z0-9-]{1,40}$")] private static partial System.Text.RegularExpressions.Regex IdRx();

    private static List<LibraryMod> Load()
    {
        using var s = typeof(ModLibrary).Assembly.GetManifestResourceStream("Halex.Core.library.json")!;
        return JsonSerializer.Deserialize<List<LibraryMod>>(s, Json.Options)!;
    }

    /// <summary>Get the newest list. True if it changed; on any problem the list we have stays.</summary>
    public static async Task<bool> RefreshAsync(HttpClient http, CancellationToken ct, string url = $"https://raw.githubusercontent.com/{Release.Repo}/main/mods/library.json")
    {
        try
        {
            var got = Usable(JsonSerializer.Deserialize<List<LibraryMod?>>(await Fetch(http, url, ct), Json.Options));
            if (got.Count == 0 || JsonSerializer.Serialize(got) == JsonSerializer.Serialize(All)) return false;
            All = got; return true;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or IOException) { Serilog.Log.Information("mod library list not refreshed: {E}", e.Message); return false; }
    }

    /// <summary>The downloaded list isn't signed, so an entry only counts if it can do no more than add content files from GitHub.</summary>
    internal static List<LibraryMod> Usable(IEnumerable<LibraryMod?>? list) => [.. (list ?? []).OfType<LibraryMod>().Where(m =>
        m is { Id: not null, Name: not null, Description: not null, Source: not null, Files.Count: > 0 } && IdRx().IsMatch(m.Id) &&
        m.Files.All(f => f is { Path: not null, Url: not null, Sha256.Length: 64 } && ModEngine.RejectName(f.Path.Replace('/', '\\')) is null
            && Uri.TryCreate(f.Url, UriKind.Absolute, out var u) && u.Scheme == "https" && u.Host is "raw.githubusercontent.com" or "github.com")).DistinctBy(m => m.Id)];

    public static bool Installed(Paths paths, LibraryMod m) => Directory.Exists(System.IO.Path.Combine(paths.Mods, m.Id));

    /// <summary>Download, verify every file, then move the finished pack into Mods. Nothing is left behind if any file is wrong.</summary>
    public static async Task InstallAsync(HttpClient http, Paths paths, LibraryMod m, CancellationToken ct)
    {
        if (Installed(paths, m)) return;
        var stage = System.IO.Path.Combine(paths.Mods, ".import-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(stage);
            foreach (var g in m.Files.GroupBy(f => (f.Url, f.Sha256))) // one sound can fill several slots
            {
                var data = await Fetch(http, g.Key.Url, ct);
                if (!Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(data)).Equals(g.Key.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new HalexException("HLX-MOD-013", "a downloaded file doesn't match the one Halex expects");
                foreach (var f in g)
                {
                    var rel = f.Path.Replace('/', '\\');
                    if (ModEngine.RejectName(rel) is { } why) throw new HalexException("HLX-MOD-013", $"{rel}: {why}");
                    var to = System.IO.Path.Combine(stage, rel); Directory.CreateDirectory(System.IO.Path.GetDirectoryName(to)!);
                    await File.WriteAllBytesAsync(to, data, ct);
                }
            }
            ModPackIO.WriteMeta(stage, new PackMeta { Name = m.Name, Author = m.Source, Description = m.Description });
            Directory.Move(stage, System.IO.Path.Combine(paths.Mods, m.Id));
        }
        finally { if (Directory.Exists(stage)) try { Directory.Delete(stage, true); } catch (IOException) { } }
    }

    /// <summary>Switch a pack on, and other library packs that fill the same files off (two cursors can't both show).</summary>
    public static void Enable(ModsManifest mods, LibraryMod m)
    {
        var mine = m.Files.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rivals = All.Where(o => o.Id != m.Id && o.Files.Any(f => mine.Contains(f.Path))).Select(o => o.Id).ToHashSet();
        foreach (var p in mods.Packs) { if (p.Id == m.Id) p.Enabled = true; else if (rivals.Contains(p.Id)) p.Enabled = false; }
    }

    private static async Task<byte[]> Fetch(HttpClient http, string url, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(TimeSpan.FromSeconds(60));
        using var res = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        res.EnsureSuccessStatusCode();
        await res.Content.LoadIntoBufferAsync(MaxBytes, cts.Token); // throws if larger
        return await res.Content.ReadAsByteArrayAsync(cts.Token);
    }
}
