namespace GraphEngine;

public class CycleDetector<TNode>(IGraph<TNode> graph) where TNode : IGraphNode
{
    public bool DetectCycles()
    {
        var visited = new HashSet<TNode>();
        var visiting = new HashSet<TNode>();
        var pending = new Stack<(TNode Node, bool Exit)>();
        foreach (var root in graph.GetNodes())
        {
            pending.Push((root, false));
            while (pending.TryPop(out var step))
            {
                if (step.Exit)
                {
                    visiting.Remove(step.Node);
                    visited.Add(step.Node);
                    continue;
                }
                if (visited.Contains(step.Node)) continue;
                if (!visiting.Add(step.Node)) return true;
                pending.Push((step.Node, true));
                foreach (var dependency in step.Node.Dependencies)
                    pending.Push((graph.GetNode(dependency), false));
            }
        }
        return false;
    }
}
