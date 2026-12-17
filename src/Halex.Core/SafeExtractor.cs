using System.IO.Compression;

namespace Halex.Core;

public sealed record ExtractLimits(int MaxEntries, long MaxFileBytes, long MaxTotalBytes, int MaxRatio = 200)
{
    public static ExtractLimits Package(long declaredSize) => new(50_000, 2L << 30, (long)(declaredSize * 1.05) + (1 << 20));
    public static ExtractLimits Mod => new(10_000, 256L << 20, 1L << 30);
}

/// <summary>Zip extraction with zip-slip/bomb/reserved-name/reparse defenses (SECURITY §4). Never uses ExtractToDirectory.</summary>
public static class SafeExtractor
{
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
        { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };

    public static void Extract(string zipPath, string destRoot, ExtractLimits limits, CancellationToken ct = default)
    {
        Directory.CreateDirectory(destRoot);
        var root = Path.GetFullPath(destRoot).TrimEnd('\\') + "\\";
        using var zip = ZipFile.OpenRead(zipPath);
        if (zip.Entries.Count > limits.MaxEntries) throw new ExtractionException("too many entries");

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var e in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var name = e.FullName;
            var isDir = name.EndsWith('/') || name.EndsWith('\\');
            // Real Roblox zips contain rooted *directory* entries ("/", "/Name/"): skip the root, strip one leading separator.
            if (isDir && name.Trim('/', '\\').Length == 0) continue;
            if (isDir && (name[0] == '/' || name[0] == '\\')) name = name[1..];

            var dest = Resolve(root, name);
            if (!seen.Add(dest)) throw new ExtractionException($"duplicate entry '{e.FullName}'");
            if (isDir) { EnsureDir(root, dest); continue; }

            if (e.Length > limits.MaxFileBytes) throw new ExtractionException($"'{e.FullName}' too large");
            if (e.Length > (1 << 20) && e.CompressedLength > 0 && e.Length / e.CompressedLength > limits.MaxRatio)
                throw new ExtractionException($"'{e.FullName}' compression ratio too high");
            total += e.Length;
            if (total > limits.MaxTotalBytes) throw new ExtractionException("total uncompressed size exceeds limit");
            if ((e.ExternalAttributes >> 16 & 0xF000) == 0xA000) throw new ExtractionException($"'{e.FullName}' is a symlink");

            EnsureDir(root, Path.GetDirectoryName(dest)!);
            using var src = e.Open();
            using var dst = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            var buf = new byte[81920];
            long written = 0; int n;
            while ((n = src.Read(buf, 0, buf.Length)) > 0)
            {
                written += n;
                if (written > e.Length || written > limits.MaxFileBytes) throw new ExtractionException($"'{e.FullName}' exceeds declared size"); // headers can lie
                dst.Write(buf, 0, n);
            }
        }
    }

    private static string Resolve(string root, string entry)
    {
        if (entry.Length == 0 || entry.IndexOfAny(['\0', ':']) >= 0 || entry.Any(char.IsControl))
            throw new ExtractionException($"illegal entry name '{entry}'");
        if (entry[0] is '/' or '\\' || entry.StartsWith("\\\\")) throw new ExtractionException($"rooted entry '{entry}'");
        foreach (var seg in entry.Split('/', '\\'))
        {
            if (seg.Length == 0) continue;
            if (seg is ".." or ".") throw new ExtractionException($"traversal in '{entry}'");
            if (seg.EndsWith('.') || seg.EndsWith(' ')) throw new ExtractionException($"bad segment in '{entry}'");
            if (Reserved.Contains(Path.GetFileNameWithoutExtension(seg))) throw new ExtractionException($"reserved name in '{entry}'");
        }
        var full = Path.GetFullPath(Path.Combine(root, entry.Replace('/', '\\')));
        // root ends with '\' so C:\root-evil can't pass as a child of C:\root
        if (!(full + "\\").StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new ExtractionException($"escapes root: '{entry}'");
        return full;
    }

    private static void EnsureDir(string root, string dir)
    {
        // refuse to walk through an existing reparse point (junction/symlink) inside the extraction root
        var rel = Path.GetRelativePath(root, dir);
        var cur = root.TrimEnd('\\');
        foreach (var seg in rel.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            if (seg == ".") continue;
            cur = Path.Combine(cur, seg);
            if (Directory.Exists(cur) && new DirectoryInfo(cur).Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new ExtractionException("reparse point in extraction path");
        }
        Directory.CreateDirectory(dir);
    }
}
