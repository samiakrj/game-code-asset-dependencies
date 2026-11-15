namespace GraphEngine.Asset;

using System.Text.Json.Serialization;

// Mirrors Unity AssetInfo JSON shape — underscore prefixes come from Unity's serialization
public class AssetDto
{
    [JsonPropertyName("_guid")]
    public string Guid { get; set; } = string.Empty;
    [JsonPropertyName("_name")]
    public string Name { get; set; } = string.Empty;
    [JsonPropertyName("_path")]
    public string Path { get; set; } = string.Empty;
    [JsonPropertyName("_type")]
    public string Type { get; set; } = string.Empty;
    [JsonPropertyName("_dependencies")]
    [JsonRequired]
    public List<string> Dependencies { get; set; } = [];
}

public class AssetListDto
{
    [JsonRequired]
    public List<AssetDto> items { get; set; } = [];
}
