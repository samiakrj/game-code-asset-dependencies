using AnalysisApi.Shared;
using AnalysisApi.Unity;

namespace DependencyExplorer.Core;

/// <summary>Holds the comparisons for the graph set that an analysis published. A null comparison has no replaced set.</summary>
public sealed record GraphChanges(string SnapshotId, GraphDiff? Asset, GraphDiff? Code, GraphDiff? CodeAsset, string? Error)
{
    /// <summary>Reads the three comparisons. A failed comparison does not fail the analysis: the result holds the error.</summary>
    /// <remarks>The API takes the project lock for each request, so the comparisons run one after another.</remarks>
    public static async Task<GraphChanges> ReadAsync(AnalysisApiClient api, string path, string snapshotId, CancellationToken token)
    {
        try
        {
            return new GraphChanges(snapshotId,
                await api.GetGraphDiffAsync(path, GraphFileKind.AssetGraph, token),
                await api.GetGraphDiffAsync(path, GraphFileKind.CodeGraph, token),
                await api.GetGraphDiffAsync(path, GraphFileKind.CodeAssetEdges, token), null);
        }
        catch (Exception error) when (error is HttpRequestException or InvalidDataException or System.Text.Json.JsonException)
        {
            return new GraphChanges(snapshotId, null, null, null, error.Message);
        }
    }

    /// <summary>Describes the node and edge changes for the status text, for example <c> Changes: +1 / −0 code nodes, …</c>.</summary>
    public string Describe()
    {
        if (Error is { } error) return $" Changes could not be read: {error}";
        if (Asset is null && Code is null) return "";
        var parts = new List<string>();
        if (Asset is { } asset && HasChanges(asset))
            parts.Add($"{Count(asset.AddedNodes, asset.RemovedNodes)} assets, {Count(asset.AddedEdges, asset.RemovedEdges)} asset edges");
        if (Code is { } code && HasChanges(code))
            parts.Add($"{Count(code.AddedNodes, code.RemovedNodes)} code nodes, {Count(code.AddedEdges, code.RemovedEdges)} code edges");
        return " Changes: " + (parts.Count == 0 ? "none" : string.Join(", ", parts)) + ".";
    }

    private static bool HasChanges(GraphDiff diff) =>
        diff.AddedNodes.Count + diff.RemovedNodes.Count + diff.AddedEdges.Count + diff.RemovedEdges.Count > 0;

    internal static string Count<T>(IReadOnlyCollection<T> added, IReadOnlyCollection<T> removed) => $"+{added.Count:N0} / −{removed.Count:N0}";
}

/// <summary>One line of the Changes list. Removed nodes and nodes of other modes have no <paramref name="NodeId"/>.</summary>
public sealed record ChangeItem(string Text, string? NodeId)
{
    public override string ToString() => Text;
}

/// <summary>Lists the changed nodes of one mode. Code-Asset mode lists asset and code nodes and counts its cross-graph edges.</summary>
public sealed record ChangesView(string Header, string Summary, IReadOnlyList<ChangeItem> Items)
{
    public static ChangesView Create(GraphChanges changes, GraphMode mode, IGraphQueryService graph)
    {
        if (changes.Error is { } error) return new("Changes", "Could not read the changes: " + error, []);
        GraphDiff?[] nodeDiffs = mode switch { GraphMode.Asset => [changes.Asset], GraphMode.Code => [changes.Code], _ => [changes.Asset, changes.Code] };
        var edgeDiff = mode switch { GraphMode.Asset => changes.Asset, GraphMode.Code => changes.Code, _ => changes.CodeAsset };
        var diffs = nodeDiffs.OfType<GraphDiff>().ToArray();
        if (diffs.Length == 0 && edgeDiff is null)
            return new("Changes", "No earlier graph set to compare with. The next analysis that changes the graphs lists its changes here.", []);
        var added = diffs.SelectMany(diff => diff.AddedNodes).ToHashSet(StringComparer.Ordinal);
        var removed = diffs.SelectMany(diff => diff.RemovedNodes).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        // The graph lists its nodes by name, so the added nodes keep that order.
        var listed = graph.Nodes.Where(node => added.Contains(node.Id)).ToArray();
        var unlisted = added.Except(listed.Select(node => node.Id)).Order(StringComparer.Ordinal);
        var items = listed.Select(node => new ChangeItem("+ " + node, node.Id))
            .Concat(unlisted.Select(id => new ChangeItem($"+ {id} (not in this mode)", null)))
            .Concat(removed.Select(id => new ChangeItem("− " + id, null))).ToArray();
        var nodes = diffs.Length == 0 ? "Nodes: not compared" : $"Nodes: {GraphChanges.Count(added, removed)}";
        var edges = edgeDiff is null ? "Edges: not compared" : $"Edges: {GraphChanges.Count(edgeDiff.AddedEdges, edgeDiff.RemovedEdges)}";
        // Same header form as the query tabs. A longer header would narrow the list beside the tab strip.
        return new($"Changes ({added.Count + removed.Length})",
            $"{nodes} · {edges}\nCompared with the graph set that the analysis replaced.", items);
    }
}
