namespace GraphEngine;

public interface IGraphNode
{
    string Id { get; }
    string Name { get; }
    List<string> Dependencies { get; }
    List<string> Dependents { get; }
}