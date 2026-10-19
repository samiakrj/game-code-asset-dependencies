namespace GraphEngine;

public interface IGraph<TNode> where TNode : IGraphNode
{
    IEnumerable<TNode> GetNodes();
    TNode GetNode(string id);
    IEnumerable<TNode> GetDependencies(string id);
    IEnumerable<TNode> GetDependents(string id);
    IEnumerable<TNode> GetTransitiveDependencies(string id);
    IEnumerable<TNode> GetImpactSet(string id);
}