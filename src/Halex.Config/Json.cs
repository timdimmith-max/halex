using System.Text.Json;
using System.Text.Json.Nodes;

namespace Halex.Config;

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        NewLine = "\n",
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Strict parse: duplicate keys are an error (default would be silent last-wins).</summary>
    public static JsonNode? Parse(string text) => JsonNode.Parse(text, null, new JsonDocumentOptions
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        AllowDuplicateProperties = false,
    });
}
