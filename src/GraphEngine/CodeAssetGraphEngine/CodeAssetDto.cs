namespace GraphEngine.CodeAsset;

using System.Text.Json.Serialization;

public class CodeAssetGraphDto
{
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; }

    [JsonRequired]
    [JsonPropertyName("edges")]
    public List<CodeAssetEdge> Edges { get; set; } = [];

    [JsonRequired]
    [JsonPropertyName("diagnostics")]
    public List<CodeAssetDiagnostic> Diagnostics { get; set; } = [];
}