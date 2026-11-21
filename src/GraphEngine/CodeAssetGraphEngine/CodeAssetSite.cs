namespace GraphEngine.CodeAsset;

public class CodeAssetSite
{
    public string Kind { get; set; } = "";
    public string? OwnerAssetGuid { get; set; }
    public string? ObjectPath { get; set; }
    public string? PropertyPath { get; set; }
    public string? Member { get; set; }

    public int? Line { get; set; }
    public int? Column { get; set; }

    public string? LookupKey { get; set; }

    public bool EditorOnly { get; set; }
    public bool IsPotential { get; set; }
}