using System.IO.Compression;
using System.Text.Json;
using Halex.Config;

namespace Halex.Core;

public sealed class PackMeta
{
    public string Name { get; set; } = "";
    public string Author { get; set; } = "";
    public string Description { get; set; } = "";
    public string Version { get; set; } = "1.0";
    /// <summary>rel path → SHA-256, written on export so an importer can detect a damaged or tampered archive.</summary>
    public Dictionary<string, string> Files { get; set; } = [];
}

public sealed record ImportItem(string Rel, long Size, string? Refused, bool WouldOverride, bool HashMismatch);
public sealed record ImportPreview(PackMeta Meta, IReadOnlyList<ImportItem> Items, string? ArchiveProblem)
{
    public int Allowed => Items.Count(i => i.Refused is null && !i.HashMismatch);
    public int Refused => Items.Count - Allowed;
    public long TotalBytes => Items.Where(i => i.Refused is null).Sum(i => i.Size);
}

/// <summary>Share and import mod packs as zips with a pack.json manifest. Previews never write anything.</summary>
public static class ModPackIO
{
    private const string MetaName = "pack.json";

    public static PackMeta ReadMeta(string packDir)
    {
        try { return JsonSerializer.Deserialize<PackMeta>(File.ReadAllText(Path.Combine(packDir, MetaName)), Json.Options) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException) { return new(); }
    }

    public static void WriteMeta(string packDir, PackMeta m) =>
        ConfigStore<Settings>.WriteAtomic(Path.Combine(packDir, MetaName), JsonSerializer.Serialize(m, Json.Options));

    /// <summary>Zip the pack's valid files plus a pack.json with their hashes. Refused files are left out.</summary>
    public static int Export(Paths paths, string packId, string zipPath, PackMeta? meta = null)
    {
        var root = Path.Combine(paths.Mods, packId);
        if (!Directory.Exists(root)) throw new HalexException("HLX-MOD-010", "pack not found");
        meta ??= ReadMeta(root);
        if (meta.Name.Length == 0) meta.Name = packId;
        meta.Files = [];
        if (File.Exists(zipPath)) File.Delete(zipPath);
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, f);
            if (rel.Equals(MetaName, StringComparison.OrdinalIgnoreCase) || ModEngine.Reject(f, rel) is not null) continue;
            zip.CreateEntryFromFile(f, rel.Replace('\\', '/'));
            meta.Files[rel] = ModEngine.Hash(f);
        }
        var e = zip.CreateEntry(MetaName);
        using (var w = new StreamWriter(e.Open(), new System.Text.UTF8Encoding(false))) w.Write(JsonSerializer.Serialize(meta, Json.Options));
        return meta.Files.Count;
    }

    /// <summary>Strip one wrapper folder (e.g. "MyPack/content/...") so the archive maps onto Roblox's layout.</summary>
    private static string Normalize(string name, string? wrapper) =>
        (wrapper is not null && name.StartsWith(wrapper + "/", StringComparison.Ordinal) ? name[(wrapper.Length + 1)..] : name).Replace('/', '\\');

    private static string? FindWrapper(IEnumerable<string> names)
    {
        var tops = names.Select(n => n.Split('/')[0]).Distinct(StringComparer.Ordinal).ToList();
        return tops.Count == 1 && !ModEngine.AllowedRoots.Contains(tops[0], StringComparer.OrdinalIgnoreCase) && !tops[0].Equals(MetaName, StringComparison.OrdinalIgnoreCase) ? tops[0] : null;
    }

    public static ImportPreview Preview(string zipPath, Func<string, bool>? existsInEnabledPack = null)
    {
        PackMeta meta = new();
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            var files = zip.Entries.Where(e => !e.FullName.EndsWith('/') && e.FullName.Length > 0).ToList();
            var wrapper = FindWrapper(files.Select(e => e.FullName.TrimStart('/')));
            var metaEntry = files.FirstOrDefault(e => Normalize(e.FullName.TrimStart('/'), wrapper).Equals(MetaName, StringComparison.OrdinalIgnoreCase));
            if (metaEntry is not null)
                try
                {
                    var buf = new byte[1 << 20]; // the declared size can lie: never unpack more than this
                    using var r = metaEntry.Open(); var n = r.ReadAtLeast(buf, buf.Length, throwOnEndOfStream: false);
                    if (n < buf.Length) meta = JsonSerializer.Deserialize<PackMeta>(System.Text.Encoding.UTF8.GetString(buf, 0, n).TrimStart((char)0xFEFF), Json.Options) ?? new();
                }
                catch (JsonException) { }
            var items = new List<ImportItem>();
            foreach (var e in files)
            {
                var rel = Normalize(e.FullName.TrimStart('/'), wrapper);
                if (rel.Equals(MetaName, StringComparison.OrdinalIgnoreCase)) continue;
                var why = ModEngine.RejectName(rel);
                if (why is null && e.Length > ModEngine.MaxFileBytes) why = "file too large";
                var mismatch = false;
                if (why is null && meta.Files.TryGetValue(rel, out var want))
                {
                    using var s = e.Open(); mismatch = !Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(s)).Equals(want, StringComparison.OrdinalIgnoreCase);
                }
                items.Add(new(rel, e.Length, why, existsInEnabledPack?.Invoke(rel) == true, mismatch));
            }
            return new(meta, items.OrderBy(i => i.Rel, StringComparer.OrdinalIgnoreCase).ToList(), null);
        }
        catch (Exception e) when (e is InvalidDataException or IOException) { return new(meta, [], "not a valid zip: " + e.Message); }
    }

    /// <summary>Extract safely into a staging folder, drop anything the policy refuses, then rename into Mods\&lt;id&gt;. Returns the pack id.</summary>
    public static string Import(Paths paths, string zipPath, string? preferredId = null)
    {
        var pv = Preview(zipPath);
        if (pv.ArchiveProblem is not null) throw new HalexException("HLX-MOD-011", pv.ArchiveProblem);
        if (pv.Allowed == 0) throw new HalexException("HLX-MOD-012", "the archive contains no usable content files");
        Directory.CreateDirectory(paths.Mods);
        var stage = Path.Combine(paths.Mods, ".import-" + Guid.NewGuid().ToString("N"));
        try
        {
            SafeExtractor.Extract(zipPath, stage, ExtractLimits.Mod);
            // unwrap a single wrapper folder
            var top = Directory.GetDirectories(stage); var topFiles = Directory.GetFiles(stage);
            var root = top.Length == 1 && topFiles.All(f => Path.GetFileName(f).Equals(MetaName, StringComparison.OrdinalIgnoreCase))
                && !ModEngine.AllowedRoots.Contains(Path.GetFileName(top[0]), StringComparer.OrdinalIgnoreCase) ? top[0] : stage;
            foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).ToList())
            {
                var rel = Path.GetRelativePath(root, f);
                if (rel.Equals(MetaName, StringComparison.OrdinalIgnoreCase)) continue;
                var bad = ModEngine.Reject(f, rel) is not null || (pv.Meta.Files.TryGetValue(rel, out var want) && !ModEngine.Hash(f).Equals(want, StringComparison.OrdinalIgnoreCase));
                if (bad) File.Delete(f);
            }
            var id = Slug(preferredId ?? (pv.Meta.Name.Length > 0 ? pv.Meta.Name : Path.GetFileNameWithoutExtension(zipPath)));
            var final = id; var n = 2;
            while (Directory.Exists(Path.Combine(paths.Mods, final))) final = $"{id}-{n++}";
            if (pv.Meta.Name.Length == 0) pv.Meta.Name = final;
            WriteMeta(root, new PackMeta { Name = pv.Meta.Name, Author = pv.Meta.Author, Description = pv.Meta.Description, Version = pv.Meta.Version });
            Directory.Move(root, Path.Combine(paths.Mods, final));
            return final;
        }
        finally { try { Directory.Delete(stage, true); } catch (IOException) { } }
    }

    public static string Slug(string s)
    {
        var id = new string(s.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
        while (id.Contains("--")) id = id.Replace("--", "-");
        if (id.Length == 0) id = "pack-" + Guid.NewGuid().ToString("N")[..6];
        return id.Length > 48 ? id[..48].Trim('-') : id;
    }
}
