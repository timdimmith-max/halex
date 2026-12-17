using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace Halex.Core;

/// <summary>Export a scrubbed diagnostics zip (SECURITY §6). Nothing is uploaded; the user saves and shares it manually.</summary>
public static class Diagnostics
{
    public sealed record ExportResult(int Files, int Redactions);

    public static ExportResult Export(Paths paths, string zipPath, string haelxVersion, IReadOnlyList<string> installedVersions)
    {
        var redactions = 0; var files = 0;
        string Clean(string t) { var s = Redactor.Scrub(t); if (s != t) redactions++; return s; }
        if (File.Exists(zipPath)) File.Delete(zipPath);
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);

        void Add(string name, string text)
        {
            var e = zip.CreateEntry(name);
            using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
            w.Write(Clean(text)); files++;
        }

        Add("system.json", JsonSerializer.Serialize(new
        {
            halex = haelxVersion, os = Environment.OSVersion.VersionString, dotnet = Environment.Version.ToString(),
            arch = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString(), robloxVersions = installedVersions,
        }, new JsonSerializerOptions { WriteIndented = true }));

        if (Directory.Exists(paths.Logs))
            foreach (var f in Directory.EnumerateFiles(paths.Logs).OrderByDescending(File.GetLastWriteTimeUtc).Take(10))
            {
                string text;
                using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(fs)) text = r.ReadToEnd();
                Add("logs/" + Path.GetFileName(f), text);
            }

        foreach (var c in new[] { "settings.json", "flags.json" })
        {
            var p = Path.Combine(paths.Config, c);
            if (File.Exists(p)) Add("config/" + c, File.ReadAllText(p));
        }
        return new(files, redactions);
    }
}
