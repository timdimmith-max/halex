using Halex.Config;

namespace Halex.Core;

public sealed record ModReport(int Applied, int Reverted, int Unchanged, IReadOnlyList<string> Warnings);
public sealed record ModConflict(string Rel, string Winner, IReadOnlyList<string> Losers);
public sealed record PlanItem(string Rel, string Pack, string Action, string? Note = null); // Action: add | replace | unchanged | revert
public sealed record ModPlan(IReadOnlyList<PlanItem> Items, IReadOnlyList<ModConflict> Conflicts, IReadOnlyList<string> Warnings)
{
    public int Changes => Items.Count(i => i.Action != "unchanged");
}
public sealed record PackFileInfo(string Rel, long Size, string? Refused, bool Disabled, string? OverriddenBy);

/// <summary>
/// Non-destructive content overlay (FEATURES F-03). Content files only: binaries/scripts are impossible by policy.
/// Write-ahead journal in ModsManifest.Applied; originals backed up under Cache\ModBackup\&lt;version&gt;.
/// Every operation holds a lock on the manifest: the settings page edits it while a launch may be applying it.
/// <see cref="Plan"/> shows exactly what <see cref="Reconcile"/> would do without touching anything.
/// </summary>
public sealed class ModEngine(Paths paths, ModsManifest manifest, Action save, HashCache? hashes = null)
{
    public static readonly string[] AllowedRoots = ["content", "PlatformContent", "ExtraContent"];
    private static readonly HashSet<string> AllowExt = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".jpg", ".jpeg", ".dds", ".ktx", ".ktx2", ".tga", ".bmp", ".ogg", ".mp3", ".wav", ".flac", ".ttf", ".otf", ".json" };
    private static readonly HashSet<string> DenyExt = new(StringComparer.OrdinalIgnoreCase)
        { ".exe", ".dll", ".sys", ".scr", ".com", ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".js", ".jse", ".wsf", ".msi", ".lnk", ".cpl", ".node", ".ocx", ".drv" };
    public const long MaxFileBytes = 256L << 20;
    public static IReadOnlyCollection<string> AllowedExtensions => AllowExt;
    public static IReadOnlyCollection<string> DeniedExtensions => DenyExt;

    private sealed record Candidate(string Rel, string Pack, string Full, int Priority);

    private string H(string file) => hashes?.Get(file) ?? Hash(file);

    /// <summary>Make the pack list match Mods\ on disk: new folders appear disabled; vanished folders drop out (their files revert).</summary>
    public void SyncPacks() { lock (manifest) SyncPacksCore(); }

    private void SyncPacksCore()
    {
        Directory.CreateDirectory(paths.Mods);
        var dirs = Directory.EnumerateDirectories(paths.Mods).Select(Path.GetFileName).Where(n => n is not null && System.Text.RegularExpressions.Regex.IsMatch(n!, "^[a-z0-9][a-z0-9-]{0,47}$")).Select(n => n!).ToHashSet();
        manifest.Packs.RemoveAll(p => !dirs.Contains(p.Id));
        foreach (var d in dirs.Where(d => manifest.Packs.All(p => p.Id != d))) manifest.Packs.Add(new() { Id = d, Name = d, Enabled = false });
    }

    /// <summary>Name-only policy (no disk access): used for previews of archives that aren't extracted yet.</summary>
    public static string? RejectName(string rel)
    {
        var segs = rel.Split('\\');
        if (rel.Contains(':') || segs.Any(s => s is ".." or "." or "" || s.EndsWith('.') || s.EndsWith(' '))) return "illegal path";
        if (!AllowedRoots.Contains(segs[0], StringComparer.OrdinalIgnoreCase) || segs.Length < 2) return "outside allowed roots (content, PlatformContent, ExtraContent)";
        var ext = Path.GetExtension(rel);
        if (DenyExt.Contains(ext)) return "executable/script type refused";
        if (!AllowExt.Contains(ext)) return $"file type '{ext}' not allowed";
        return null;
    }

    public static string? Reject(string full, string rel)
    {
        if (RejectName(rel) is { } r) return r;
        var fi = new FileInfo(full);
        if (fi.Attributes.HasFlag(FileAttributes.ReparsePoint)) return "reparse point";
        if (fi.Length > MaxFileBytes) return "file too large";
        return null;
    }

    private static bool IsDisabled(ModPack p, string rel) => p.DisabledFiles.Any(d => d.Equals(rel, StringComparison.OrdinalIgnoreCase));

    /// <summary>All valid files from enabled packs; for each path the highest-priority pack wins. Conflicts list every overridden provider.</summary>
    private List<(Candidate Win, string Sha)> Collect(List<string> warnings, List<ModConflict> conflicts)
    {
        var by = new Dictionary<string, List<Candidate>>(StringComparer.OrdinalIgnoreCase);
        foreach (var pack in manifest.Packs.Where(p => p.Enabled).OrderBy(p => p.Priority).ThenBy(p => p.Id, StringComparer.Ordinal))
        {
            var root = Path.Combine(paths.Mods, pack.Id);
            if (!Directory.Exists(root)) continue;
            foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, f);
                if (rel.Equals("pack.json", StringComparison.OrdinalIgnoreCase) || IsDisabled(pack, rel)) continue;
                var why = Reject(f, rel);
                if (why is not null) { warnings.Add($"{pack.Id}\\{rel}: {why}"); continue; }
                if (!by.TryGetValue(rel, out var l)) by[rel] = l = [];
                l.Add(new(rel, pack.Id, f, pack.Priority));
            }
        }
        var res = new List<(Candidate, string)>();
        foreach (var (rel, l) in by)
        {
            var win = l[^1];
            if (l.Count > 1) conflicts.Add(new(rel, win.Pack, l.Take(l.Count - 1).Select(c => c.Pack).ToList()));
            res.Add((win, H(win.Full)));
        }
        return res;
    }

    /// <summary>Every file in a pack with its policy verdict and whether another enabled pack currently overrides it.</summary>
    public IReadOnlyList<PackFileInfo> PackFiles(string packId) => PackFiles(packId, Conflicts());

    /// <param name="conflicts">from <see cref="Conflicts"/>: listing many packs then walks the files once, not once per pack</param>
    public IReadOnlyList<PackFileInfo> PackFiles(string packId, IReadOnlyList<ModConflict> conflicts) { lock (manifest) return PackFilesCore(packId, conflicts); }

    private IReadOnlyList<PackFileInfo> PackFilesCore(string packId, IReadOnlyList<ModConflict> conflicts)
    {
        var pack = manifest.Packs.FirstOrDefault(p => p.Id == packId); var root = Path.Combine(paths.Mods, packId);
        if (pack is null || !Directory.Exists(root)) return [];
        var res = new List<PackFileInfo>();
        foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            var rel = Path.GetRelativePath(root, f);
            if (rel.Equals("pack.json", StringComparison.OrdinalIgnoreCase)) continue;
            var over = conflicts.FirstOrDefault(c => c.Rel.Equals(rel, StringComparison.OrdinalIgnoreCase) && c.Losers.Contains(packId))?.Winner;
            res.Add(new(rel, new FileInfo(f).Length, Reject(f, rel), IsDisabled(pack, rel), over));
        }
        return res;
    }

    public IReadOnlyList<ModConflict> Conflicts() { lock (manifest) { var w = new List<string>(); var c = new List<ModConflict>(); Collect(w, c); return c; } }

    /// <summary>Read-only preview of what the next Reconcile would change in <paramref name="guid"/>.</summary>
    public ModPlan Plan(string guid, bool revertOnly = false) { lock (manifest) return PlanCore(guid, revertOnly); }

    private ModPlan PlanCore(string guid, bool revertOnly)
    {
        var warnings = new List<string>(); var conflicts = new List<ModConflict>();
        var want = revertOnly ? [] : Collect(warnings, conflicts);
        var dir = paths.Version(guid);
        var applied = manifest.Applied is { } a && a.Version == guid ? a.Files : [];
        var wantKeys = want.Select(w => w.Win.Rel).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var items = new List<PlanItem>();
        foreach (var f in applied.Where(f => !wantKeys.Contains(f.Rel))) items.Add(new(f.Rel, f.Pack, "revert", f.OrigSha256 is null ? "added file will be removed" : "original restored"));
        foreach (var (c, sha) in want)
        {
            var target = Path.Combine(dir, c.Rel);
            var entry = applied.FirstOrDefault(f => f.Rel.Equals(c.Rel, StringComparison.OrdinalIgnoreCase));
            string? cur = null; try { cur = File.Exists(target) ? H(target) : null; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { warnings.Add($"{c.Rel}: in use"); }
            if (entry is not null && entry.ModSha256 == sha && cur == sha) items.Add(new(c.Rel, c.Pack, "unchanged"));
            else if (cur is null) items.Add(new(c.Rel, c.Pack, "add", "new file"));
            else items.Add(new(c.Rel, c.Pack, "replace", "original is backed up"));
        }
        return new(items.OrderBy(i => i.Rel, StringComparer.OrdinalIgnoreCase).ToList(), conflicts, warnings);
    }

    public ModReport Reconcile(string guid, bool revertOnly = false) { lock (manifest) return ReconcileCore(guid, revertOnly); }

    private ModReport ReconcileCore(string guid, bool revertOnly)
    {
        var warnings = new List<string>(); var conflicts = new List<ModConflict>();
        var want = revertOnly ? [] : Collect(warnings, conflicts);
        var dir = paths.Version(guid);
        var bakRoot = Path.Combine(paths.Cache, "ModBackup", guid);
        var wantKeys = want.Select(w => w.Win.Rel).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // new version = pristine tree; previous journal no longer describes this directory
        if (manifest.Applied is null || manifest.Applied.Version != guid)
            manifest.Applied = new() { Version = guid };
        var ap = manifest.Applied;

        // fast path: journal already matches exactly what we'd apply (hash cache makes this near-free on repeat launches)
        if (ap.State == "committed" && ap.Files.Count == want.Count && ap.Files.All(f => wantKeys.Contains(f.Rel)) && SameAsDisk(dir, ap, want))
        { hashes?.Save(); return new(0, 0, want.Count, warnings); }

        ap.State = "pending"; ap.AppliedAt = DateTime.UtcNow.ToString("o"); save(); // write-ahead

        int applied = 0, reverted = 0, same = 0;
        foreach (var f in ap.Files.Where(f => !wantKeys.Contains(f.Rel)).ToList())
        {
            try { Revert(dir, f); hashes?.Forget(Path.Combine(dir, f.Rel)); ap.Files.Remove(f); reverted++; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { warnings.Add($"{f.Rel}: revert failed ({e.Message})"); f.Status = "reverting"; }
        }

        // Pass A: decide + back up + journal EVERY planned file (status "pending") before touching any target.
        // If we die after this save, the next run still knows each file's true original and backup (no data loss).
        var todo = new List<(Candidate W, string Sha, AppliedFile Entry)>();
        foreach (var (w, sha) in want)
        {
            var target = Path.Combine(dir, w.Rel);
            var entry = ap.Files.FirstOrDefault(f => f.Rel.Equals(w.Rel, StringComparison.OrdinalIgnoreCase));
            try
            {
                var cur = File.Exists(target) ? H(target) : null; // a locked file throws here: skip it, never fail the launch
                if (entry is not null && entry.ModSha256 == sha && cur == sha) { same++; continue; }
                string? orig, backupRel = null;
                if (entry is not null && (cur == entry.ModSha256 || cur == entry.OrigSha256) && (entry.OrigSha256 is not null || cur is not null || entry.Status == "pending"))
                { orig = entry.OrigSha256; backupRel = entry.Backup; if (cur is not null && cur == entry.OrigSha256 && backupRel is null) { var bk = Path.Combine(bakRoot, w.Rel); Directory.CreateDirectory(Path.GetDirectoryName(bk)!); File.Copy(target, bk, true); backupRel = Path.GetRelativePath(paths.Root, bk); } }
                else if (cur is null) orig = null;
                else
                {
                    orig = cur; // genuine original (or something Roblox/AV changed under us: treat as the new original)
                    var backup = Path.Combine(bakRoot, w.Rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                    File.Copy(target, backup, true);
                    backupRel = Path.GetRelativePath(paths.Root, backup);
                }
                ap.Files.RemoveAll(f => f.Rel.Equals(w.Rel, StringComparison.OrdinalIgnoreCase));
                var ne = new AppliedFile { Rel = w.Rel, Pack = w.Pack, ModSha256 = sha, OrigSha256 = orig, Backup = backupRel, Status = "pending" };
                ap.Files.Add(ne); todo.Add((w, sha, ne));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { warnings.Add($"{w.Rel}: skipped ({e.Message})"); } // locked file: never fail the launch for a mod
        }
        if (todo.Count > 0) save();

        // Pass B: write the files, flipping each journal entry to "applied".
        foreach (var (w, sha, entry) in todo)
        {
            var target = Path.Combine(dir, w.Rel);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                var tmp = target + ".halex-tmp";
                File.Copy(w.Full, tmp, true);
                File.Move(tmp, target, true);
                hashes?.Forget(target);
                entry.Status = "applied"; applied++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { warnings.Add($"{w.Rel}: skipped ({e.Message})"); ap.Files.Remove(entry); } // never written: drop the entry (the backup is harmless)
        }

        ap.State = "committed"; save(); hashes?.Save();
        return new(applied, reverted, same, warnings);
    }

    private bool SameAsDisk(string dir, AppliedMods ap, List<(Candidate Win, string Sha)> want)
    {
        try
        {
            foreach (var (w, sha) in want)
            {
                var e = ap.Files.FirstOrDefault(f => f.Rel.Equals(w.Rel, StringComparison.OrdinalIgnoreCase));
                var t = Path.Combine(dir, w.Rel);
                if (e is null || e.ModSha256 != sha || !File.Exists(t) || H(t) != sha) return false;
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private void Revert(string versionDir, AppliedFile f)
    {
        var target = Path.Combine(versionDir, f.Rel);
        if (f.OrigSha256 is null) { if (File.Exists(target)) File.Delete(target); return; }
        if (f.Backup is null) throw new IOException("backup missing");
        File.Copy(Path.Combine(paths.Root, f.Backup), target, true);
    }

    /// <summary>Delete backups for versions that no longer exist.</summary>
    public void PruneBackups(IReadOnlySet<string> liveVersions)
    {
        var root = Path.Combine(paths.Cache, "ModBackup");
        if (!Directory.Exists(root)) return;
        foreach (var d in Directory.EnumerateDirectories(root))
            if (!liveVersions.Contains(Path.GetFileName(d))) try { Directory.Delete(d, true); } catch (IOException) { }
    }

    public static string Hash(string file)
    {
        using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(s));
    }
}
