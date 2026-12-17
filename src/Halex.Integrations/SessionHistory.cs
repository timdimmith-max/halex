using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Halex.Integrations;

public sealed record SessionRecord(string Id, DateTime Start, DateTime End, long? PlaceId, string? GameName, string? JobIdHash, string? Region, int DurationSec, string Exit, string RobloxVersion);

/// <summary>Append-only JSONL. Job IDs are stored hashed, IPs never (CONFIG_SCHEMA §6).</summary>
public sealed class SessionHistory(string path, int maxEntries)
{
    public static string HashJob(string? job) => job is null ? "" : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(job)))[..12];

    public void Append(SessionRecord r)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.AppendAllText(path, JsonSerializer.Serialize(r) + "\n");
        var lines = File.ReadAllLines(path);
        if (lines.Length > maxEntries) File.WriteAllLines(path, lines[^maxEntries..]);
    }

    public IReadOnlyList<SessionRecord> ReadAll()
    {
        if (!File.Exists(path)) return [];
        var l = new List<SessionRecord>();
        foreach (var line in File.ReadAllLines(path))
            try { if (JsonSerializer.Deserialize<SessionRecord>(line) is { } r) l.Add(r); } catch (JsonException) { } // torn last line
        return l;
    }

    public void Clear() { if (File.Exists(path)) File.Delete(path); }
}
