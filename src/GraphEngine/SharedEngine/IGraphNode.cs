namespace GraphEngine;

public interface IGraphNode
{
    string Id { get; }
    List<string> Dependencies { get; }
}