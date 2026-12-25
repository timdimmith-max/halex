using System.Text.Json;
using System.Text.Json.Nodes;

namespace Halex.Config;

/// <summary>
/// Load/migrate/save one JSON file (CONFIG_SCHEMA §7). Corrupt => quarantined + defaults; newer schema => read-only.
/// Migrations are pure JsonObject transforms; migrations[i] upgrades schema (i+1) -> (i+2).
/// </summary>
public sealed class ConfigStore<T> where T : class, IVersioned, new()
{
    private readonly string _path, _backupDir;
    private readonly int _current;
    private readonly IReadOnlyList<Func<JsonObject, JsonObject>> _migrations;

    public T Value { get; set; } = new();
    public bool ReadOnly { get; private set; }
    public List<string> Notices { get; } = [];

    public ConfigStore(string path, int current, string backupDir, IReadOnlyList<Func<JsonObject, JsonObject>>? migrations = null)
    {
        (_path, _current, _backupDir, _migrations) = (path, current, backupDir, migrations ?? []);
        if (_migrations.Count != _current - 1)
            throw new InvalidOperationException($"{typeof(T).Name}: {_current - 1} migrations required, have {_migrations.Count}");
    }

    public T Load()
    {
        Notices.Clear(); ReadOnly = false;
        if (!File.Exists(_path)) return Value = new T { SchemaVersion = _current };
        try { return Value = Read(); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { Quarantine(e.Message); }

        // corrupt: the copy from the previous save is almost always intact
        if (File.Exists(_path + ".bak"))
            try
            {
                File.Copy(_path + ".bak", _path);
                Value = Read();
                Notices.Add($"{Path.GetFileName(_path)} was restored from its last good copy.");
                return Value;
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or IOException) { File.Delete(_path); }
        Notices.Add($"{Path.GetFileName(_path)}: defaults loaded.");
        return Value = new T { SchemaVersion = _current };
    }

    private T Read()
    {
        var obj = Json.Parse(ReadText()) as JsonObject ?? throw new JsonException("root is not an object");
        DropNulls(obj);
        var v = obj["schemaVersion"]?.GetValue<int>() ?? 1;
        if (v < 1) throw new JsonException("bad schemaVersion");
        if (v > _current)
        {
            ReadOnly = true;
            Notices.Add($"{Path.GetFileName(_path)} was written by a newer Halex (schema {v}); editing disabled.");
        }
        else if (v < _current)
        {
            Directory.CreateDirectory(_backupDir);
            File.Copy(_path, Path.Combine(_backupDir, $"{Path.GetFileNameWithoutExtension(_path)}.v{v}.{Stamp()}.json"), true);
            for (var i = v; i < _current; i++) obj = _migrations[i - 1](obj);
            obj["schemaVersion"] = _current;
        }

        var value = obj.Deserialize<T>(Json.Options) ?? new T { SchemaVersion = _current };
        if (v < _current) { Value = value; Save(); }
        return value;
    }

    private string ReadText()
    {
        for (var i = 0; ; i++)
            try { return File.ReadAllText(_path); }
            catch (IOException) when (i < 10) { Thread.Sleep(100); } // antivirus or a backup tool holding the file for a moment
    }

    /// <summary>A null section or list means "use the default"; deserializing it would leave a null that crashes later.</summary>
    private static void DropNulls(JsonNode? n)
    {
        if (n is JsonObject o)
        {
            foreach (var k in o.Where(kv => kv.Value is null).Select(kv => kv.Key).ToList()) o.Remove(k);
            foreach (var kv in o) DropNulls(kv.Value);
        }
        else if (n is JsonArray a)
        {
            for (var i = a.Count - 1; i >= 0; i--) if (a[i] is null) a.RemoveAt(i);
            foreach (var x in a) DropNulls(x);
        }
    }

    public void Save()
    {
        if (ReadOnly) throw new InvalidOperationException("config is read-only (newer schema)");
        WriteAtomic(_path, JsonSerializer.Serialize(Value, Json.Options), keepBackup: true);
    }

    public static void WriteAtomic(string path, string text, bool keepBackup = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(new System.Text.UTF8Encoding(false).GetBytes(text));
            fs.Flush(flushToDisk: keepBackup); // config must survive a power cut; caches can be rebuilt
        }
        if (File.Exists(path)) File.Replace(tmp, path, keepBackup ? path + ".bak" : null); else File.Move(tmp, path);
    }

    private void Quarantine(string why)
    {
        Directory.CreateDirectory(_backupDir);
        var dest = Path.Combine(_backupDir, $"{Path.GetFileName(_path)}.corrupt-{Stamp()}");
        File.Move(_path, dest, true);
        Notices.Add($"{Path.GetFileName(_path)} was invalid ({why}); moved to {dest}.");
    }

    private static string Stamp() => DateTime.UtcNow.ToString("yyyyMMddTHHmmssfff");
}
