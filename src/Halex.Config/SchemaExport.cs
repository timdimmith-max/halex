using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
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

    // A private copy with an explicit resolver: Json.Options may already be locked (used for serialization) without one set,
    // which made the exporter throw depending on test/run order.
    private static readonly JsonSerializerOptions Opts = new(Json.Options) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

    private static string Of<T>() => JsonSchemaExporter.GetJsonSchemaAsNode(Opts, typeof(T)).ToJsonString(Opts).Replace("\r\n", "\n") + "\n";
}
