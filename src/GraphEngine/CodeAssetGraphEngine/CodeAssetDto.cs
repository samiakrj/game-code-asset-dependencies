namespace GraphEngine.CodeAsset;

using System.Text.Json.Serialization;

public class CodeAssetGraphDto
{
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; }

    [JsonPropertyName("edges")]
    public List<CodeAssetEdge> Edges { get; set; } = [];

    [JsonPropertyName("diagnostics")]
    public List<CodeAssetDiagnostic> Diagnostics { get; set; } = [];
}