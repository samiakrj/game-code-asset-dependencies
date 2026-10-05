namespace GraphEngine;

public interface IGraph<TNode> where TNode : IGraphNode
{
    IEnumerable<TNode> GetNodes();
    TNode GetNode(string id);
}