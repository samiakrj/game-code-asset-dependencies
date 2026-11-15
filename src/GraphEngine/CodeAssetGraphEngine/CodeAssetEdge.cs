namespace GraphEngine.CodeAsset;

public class CodeAssetEdge
{
    public string SourceNodeId { get; set; } = "";
    public string TargetNodeId { get; set; } = "";
    public string Relationship { get; set; } = "";
    public string CodeFilePath { get; set; } = "";

    public List<CodeAssetSite> Sites { get; set; } = [];
}