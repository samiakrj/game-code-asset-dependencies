namespace GraphEngine.Asset;

using System.Text.Json;

public class AssetGraphEngine
{
    private AssetGraph _graph = new();

    public AssetGraph GetGraph() => _graph;

    /// <summary>Loads an asset scan that contains an items array. Keeps the current graph if the input is invalid.</summary>
    /// <exception cref="InvalidDataException">The scan has invalid records, duplicate IDs, or missing dependencies.</exception>
    public void Build(string json)
    {
        var list = JsonSerializer.Deserialize<AssetListDto>(json) ?? throw new ArgumentException("Invalid JSON");
        if (list.items is null || list.items.Any(asset => asset is null || string.IsNullOrWhiteSpace(asset.Guid)
            || asset.Dependencies is null || asset.Dependencies.Any(string.IsNullOrWhiteSpace)))
            throw new InvalidDataException("Asset scans require nonnull items, nonempty GUIDs, and dependency arrays with nonempty IDs.");

        var newGraph = new AssetGraph();
        foreach (var asset in list.items)
        {
            var node = new AssetNode { Id = asset.Guid, Name = asset.Name, Path = asset.Path, Type = asset.Type };
            if (!newGraph.AddNode(node))
                throw new InvalidDataException($"Duplicate asset ID found: {node.Id} ({node.Name}).");
        }
        foreach (var asset in list.items)
            foreach (var dependency in asset.Dependencies)
                if (!newGraph.AddEdge(asset.Guid, dependency))
                    throw new InvalidDataException($"Asset {asset.Guid} depends on missing asset {dependency}.");

        _graph = newGraph;
    }
}

public class AssetGraph : Graph<AssetNode>
{
    /// <summary>Records that <paramref name="fromId"/> depends on <paramref name="toId"/>. Returns false when an asset is missing.</summary>
    public bool AddEdge(string fromId, string toId) => Link(fromId, toId);
}
