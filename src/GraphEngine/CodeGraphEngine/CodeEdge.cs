namespace GraphEngine.Code;

//Representation of an call as a edge
public class CodeEdge
{
    public string SourceNodeId { get; set; } = string.Empty;
    public string TargetNodeId { get; set; } = string.Empty;
    public string Relationship { get; set; } = string.Empty;
}