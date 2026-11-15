namespace GraphEngine.Code;

using System.Text.Json.Serialization;

// Mirrors CodeGraphExtractor JSON output
public class CodeGraphDto
{
    [JsonPropertyName("schemaVersion")]
    [JsonRequired]
    public int SchemaVersion { get; set; }
    [JsonPropertyName("nodes")]
    [JsonRequired]
    public List<CodeNodeDto> Nodes { get; set; } = [];
    [JsonPropertyName("edges")]
    [JsonRequired]
    public List<CodeEdgeDto> Edges { get; set; } = [];
    [JsonPropertyName("fileEdges")]
    [JsonRequired]
    public List<CodeFileEdgeDto> FileEdges { get; set; } = [];
}

public class CodeNodeDto
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;
    [JsonPropertyName("qualifiedName")]
    public string QualifiedName { get; set; } = string.Empty;
    [JsonPropertyName("kind")]
    public string Kind { get; set; } = string.Empty;
    [JsonPropertyName("declarations")]
    [JsonRequired]
    public List<CodeDeclarationDto> Declarations { get; set; } = [];
}

public class CodeDeclarationDto
{
    [JsonPropertyName("filePath")]
    public string FilePath { get; set; } = string.Empty;
    [JsonPropertyName("line")]
    public int Line { get; set; }
}

public class CodeEdgeDto
{
    [JsonPropertyName("sourceNodeId")]
    public string SourceNodeId { get; set; } = string.Empty;
    [JsonPropertyName("targetNodeId")]
    public string TargetNodeId { get; set; } = string.Empty;
    [JsonPropertyName("relationship")]
    public string Relationship { get; set; } = string.Empty;
}

public class CodeFileEdgeDto
{
    [JsonPropertyName("sourceFilePath")]
    public string SourceFilePath { get; set; } = string.Empty;
    [JsonPropertyName("targetFilePath")]
    public string TargetFilePath { get; set; } = string.Empty;
    [JsonPropertyName("relationship")]
    public string Relationship { get; set; } = string.Empty;
}
