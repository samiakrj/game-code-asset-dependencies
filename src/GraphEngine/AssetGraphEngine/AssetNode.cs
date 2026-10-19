namespace GraphEngine.Asset;

//Representation of an asset as a node
public class AssetNode : IGraphNode
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public List<string> Dependencies { get; set; } = [];
    public List<string> Dependents { get; set; } = [];
}
