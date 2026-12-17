using System.Text.Json;
using System.Text.RegularExpressions;

namespace Halex.Core;

public sealed record CompleteMarker(string Guid, string CompletedAt, long SizeBytes);

public sealed partial class VersionStore(Paths paths)
{
    public const string Marker = ".halex-complete";
    public const string PlayerExe = "RobloxPlayerBeta.exe";

    [GeneratedRegex("^version-[0-9a-f]{16}$")] private static partial Regex GuidRx();

    public bool IsComplete(string guid)
    {
        var d = paths.Version(guid);
        return File.Exists(Path.Combine(d, Marker)) && File.Exists(Path.Combine(d, PlayerExe));
    }

    public IReadOnlyList<string> List() => !Directory.Exists(paths.Versions) ? [] :
        Directory.EnumerateDirectories(paths.Versions).Select(Path.GetFileName).Where(n => n is not null && GuidRx().IsMatch(n)).Select(n => n!)
            .Where(IsComplete).OrderByDescending(g => Directory.GetCreationTimeUtc(paths.Version(g))).ToList();

    public CompleteMarker? ReadMarker(string guid)
    {
        try { return JsonSerializer.Deserialize<CompleteMarker>(File.ReadAllText(Path.Combine(paths.Version(guid), Marker))); }
        catch (Exception e) when (e is IOException or JsonException) { return null; }
    }

    /// <summary>Delete every complete version not in <paramref name="keep"/> and not running. Rename-to-trash first (atomic), delete after.</summary>
    public IReadOnlyList<string> Prune(IReadOnlySet<string> keep, Func<string, bool>? isRunning = null)
    {
        isRunning ??= d => ProcessProbe.PlayerRunningIn(d);
        var removed = new List<string>();
        foreach (var g in List().Where(g => !keep.Contains(g)))
        {
            var dir = paths.Version(g);
            if (isRunning(dir)) continue;
            var trash = Path.Combine(paths.Versions, $".trash-{Guid.NewGuid():N}");
            try { Directory.Move(dir, trash); removed.Add(g); } catch (IOException) { }
        }
        SweepTrash();
        return removed;
    }

    /// <summary>Remove leftover .trash-* and stale .staging-* (older than 1h and unlocked).</summary>
    public void SweepTrash()
    {
        if (!Directory.Exists(paths.Versions)) return;
        foreach (var d in Directory.EnumerateDirectories(paths.Versions))
        {
            var n = Path.GetFileName(d);
            var stale = n.StartsWith(".trash-") || (n.StartsWith(".staging-") && Directory.GetLastWriteTimeUtc(d) < DateTime.UtcNow.AddHours(-1));
            if (stale) try { Directory.Delete(d, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
