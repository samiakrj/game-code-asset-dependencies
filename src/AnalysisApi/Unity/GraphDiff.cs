using System.Text.Json;
using AnalysisApi.Shared;

namespace AnalysisApi.Unity;

internal static class GraphDiffs
{
    public static GraphDiff Compare(GraphFileKind kind, string previousPath, string currentPath, string previousId, string currentId)
    {
        var (previousNodes, previousEdges) = Read(kind, previousPath);
        var (currentNodes, currentEdges) = Read(kind, currentPath);
        return new GraphDiff(kind, previousId, currentId,
            currentNodes.Except(previousNodes).Order(StringComparer.Ordinal).ToArray(),
            previousNodes.Except(currentNodes).Order(StringComparer.Ordinal).ToArray(),
            Sort(currentEdges.Except(previousEdges)), Sort(previousEdges.Except(currentEdges)));
    }

    private static GraphDiffEdge[] Sort(IEnumerable<GraphDiffEdge> edges) => edges.OrderBy(edge => edge.Source, StringComparer.Ordinal)
        .ThenBy(edge => edge.Target, StringComparer.Ordinal).ThenBy(edge => edge.Relationship, StringComparer.Ordinal).ToArray();

    private static (HashSet<string> Nodes, HashSet<GraphDiffEdge> Edges) Read(GraphFileKind kind, string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = document.RootElement;
        var nodes = new HashSet<string>(StringComparer.Ordinal);
        var edges = new HashSet<GraphDiffEdge>();
        if (kind == GraphFileKind.AssetGraph)
        {
            foreach (var asset in root.GetProperty("items").EnumerateArray())
            {
                var guid = asset.GetProperty("_guid").GetString()!;
                nodes.Add(guid);
                foreach (var dependency in asset.GetProperty("_dependencies").EnumerateArray())
                    edges.Add(new GraphDiffEdge(guid, dependency.GetString()!, "DependsOn"));
            }
            return (nodes, edges);
        }
        if (kind == GraphFileKind.CodeGraph)
            foreach (var node in root.GetProperty("nodes").EnumerateArray()) nodes.Add(node.GetProperty("id").GetString()!);
        foreach (var edge in root.GetProperty("edges").EnumerateArray())
            edges.Add(new GraphDiffEdge(edge.GetProperty("sourceNodeId").GetString()!, edge.GetProperty("targetNodeId").GetString()!,
                edge.GetProperty("relationship").GetString()!));
        return (nodes, edges);
    }
}
