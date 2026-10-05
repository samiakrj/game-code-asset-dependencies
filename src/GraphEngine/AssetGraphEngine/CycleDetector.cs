namespace GraphEngine.Asset;

public class CycleDetector
{
    private readonly AssetGraph _graph;
    private HashSet<AssetNode> _visited; //Nodes already explored
    private HashSet<AssetNode> _visiting; //Nodes currently exploring

    public CycleDetector(AssetGraph graph)
    {
        _graph = graph;
        _visited = new HashSet<AssetNode>();
        _visiting = new HashSet<AssetNode>(); 
    }

    //Checks if there are any cycles. Returns false if no cylce is found.
    public bool DetectCycles()
    {
        _visited.Clear();
        _visiting.Clear();
        foreach (var node in _graph.GetNodes())
        {
            if (!_visited.Contains(node))
            {   
                //DFS Recursive search 
                if (DetectCyclesHelper(node))
                {
                    return true;
                }
            }
        }
        return false;
    }

    //DFS recursive search. Returns false if no cycle is detected.
    //If visiting detects a node that is already in the path it is following it will give cycle.
    private bool DetectCyclesHelper(AssetNode node)
    {
        _visiting.Add(node);
        foreach (var dep in node.Dependencies)
        {
            var depNode = _graph.GetNode(dep);
            if (_visiting.Contains(depNode))
            {
                Console.WriteLine($"Cycle detected: {node.Id} -> {depNode.Id}"); //COME BACK give error at frontend
                return true;
            }
            if (!_visited.Contains(depNode))
            {
                if (DetectCyclesHelper(depNode))
                {
                    return true;
                }
            }
        }
        _visiting.Remove(node);
        _visited.Add(node);
        return false;
    }

}
