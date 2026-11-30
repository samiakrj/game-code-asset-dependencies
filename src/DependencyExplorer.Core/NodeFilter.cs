namespace DependencyExplorer.Core;

/// <summary>Filters the node list by search text, connections, git changes, and hidden packages.</summary>
/// <param name="Search">Text to find in the name, path, kind, ID, or qualified name. Case is ignored.</param>
/// <param name="ConnectedOnly">Keep only nodes that have a dependency or a dependent.</param>
/// <param name="ChangedNodes">The node IDs that the selected git changes match. Null keeps all nodes.</param>
/// <param name="HiddenPackages">Package names whose nodes are hidden.</param>
public sealed record NodeFilter(string Search, bool ConnectedOnly, IReadOnlySet<string>? ChangedNodes, IReadOnlySet<string> HiddenPackages)
{
    /// <summary>The largest number of nodes that the list shows.</summary>
    public const int DisplayLimit = 500;

    public IReadOnlyList<NodeInfo> Apply(IGraphQueryService graph)
    {
        var term = Search.Trim();
        return graph.Nodes
            .Where(n => $"{n.Name} {n.Path} {n.Kind} {n.Id} {n.QualifiedName}".Contains(term, StringComparison.OrdinalIgnoreCase))
            .Where(n => !ConnectedOnly || graph.NodesWithConnections.Contains(n.Id))
            .Where(n => ChangedNodes is null || ChangedNodes.Contains(n.Id))
            .Where(n => GetPackageName(n.Path) is not { } package || !HiddenPackages.Contains(package))
            .ToArray();
    }

    /// <summary>Gives the package name of a <c>Packages/&lt;name&gt;/…</c> path, or null for other paths.</summary>
    public static string? GetPackageName(string path)
    {
        const string prefix = "Packages/";
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 ? parts[1] : null;
    }

    /// <summary>Lists the package names of the graph's nodes in name order.</summary>
    public static IReadOnlyList<string> GetPackages(IGraphQueryService graph) => graph.Nodes
        .Select(node => GetPackageName(node.Path)).OfType<string>()
        .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
}
