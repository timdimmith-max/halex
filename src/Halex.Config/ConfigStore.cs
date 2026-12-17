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

        JsonObject? obj;
        try { obj = Json.Parse(File.ReadAllText(_path)) as JsonObject; if (obj is null) throw new JsonException("root is not an object"); }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            Quarantine(e.Message);
            return Value = new T { SchemaVersion = _current };
        }

        var v = obj["schemaVersion"]?.GetValue<int>() ?? 1;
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

        try { Value = obj.Deserialize<T>(Json.Options) ?? new T { SchemaVersion = _current }; }
        catch (JsonException e) { Quarantine(e.Message); return Value = new T { SchemaVersion = _current }; }

        if (v < _current) Save();
        return Value;
    }

    public void Save()
    {
        if (ReadOnly) throw new InvalidOperationException("config is read-only (newer schema)");
        WriteAtomic(_path, JsonSerializer.Serialize(Value, Json.Options));
    }

    public static void WriteAtomic(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text, new System.Text.UTF8Encoding(false));
        if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
    }

    private void Quarantine(string why)
    {
        Directory.CreateDirectory(_backupDir);
        var dest = Path.Combine(_backupDir, $"{Path.GetFileName(_path)}.corrupt-{Stamp()}");
        File.Move(_path, dest, true);
        Notices.Add($"{Path.GetFileName(_path)} was invalid ({why}); moved to {dest}. Defaults loaded.");
    }

    private static string Stamp() => DateTime.UtcNow.ToString("yyyyMMddTHHmmssfff");
}
