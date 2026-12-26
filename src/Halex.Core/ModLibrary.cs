using System.Net.Http;
using System.Text.Json;
using Halex.Config;

namespace Halex.Core;

public sealed record LibraryFile(string Path, string Url, string Sha256);
public sealed record LibraryMod(string Id, string Name, string Description, string Source, IReadOnlyList<LibraryFile> Files);

/// <summary>Ready-made mods. The list (with a hash per file) ships inside Halex; the files are fetched from GitHub when the user adds one.</summary>
public static class ModLibrary
{
    private const int MaxBytes = 20 << 20;

    public static IReadOnlyList<LibraryMod> All { get; } = Load();

    private static List<LibraryMod> Load()
    {
        using var s = typeof(ModLibrary).Assembly.GetManifestResourceStream("Halex.Core.library.json")!;
        return JsonSerializer.Deserialize<List<LibraryMod>>(s, Json.Options)!;
    }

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
