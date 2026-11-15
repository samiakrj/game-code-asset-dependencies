namespace GraphEngine;

/// <summary>Provides breadth-first dependency traversal for asset and code graphs.</summary>
public static class GraphTraversal
{
    public static IEnumerable<TNode> Traverse<TNode>(string rootId, IEnumerable<TNode> startingNodes,
        Func<string, IEnumerable<TNode>> getNextNodes) where TNode : IGraphNode
    {
        var visited = new HashSet<string> { rootId };
        var pending = new Queue<TNode>(startingNodes);
        while (pending.TryDequeue(out var node))
        {
            if (!visited.Add(node.Id)) continue;
            yield return node;
            foreach (var next in getNextNodes(node.Id))
                if (!visited.Contains(next.Id)) pending.Enqueue(next);
        }
    }
}
