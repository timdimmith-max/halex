using System.Text.Json.Schema;

namespace Halex.Config;

/// <summary>JSON Schema files generated from the config models (committed under /schemas; a test fails on drift).</summary>
public static class SchemaExport
{
    public static IReadOnlyDictionary<string, string> All() => new SortedDictionary<string, string>(StringComparer.Ordinal)
    {
        ["settings.schema.json"] = Of<Settings>(),
        ["flags.schema.json"] = Of<FlagsFile>(),
        ["state.schema.json"] = Of<StateFile>(),
        ["mods_manifest.schema.json"] = Of<ModsManifest>(),
        ["profile.schema.json"] = Of<Profile>(),
    };

    private static string Of<T>() => JsonSchemaExporter.GetJsonSchemaAsNode(Json.Options, typeof(T)).ToJsonString(Json.Options).Replace("\r\n", "\n") + "\n";
}
