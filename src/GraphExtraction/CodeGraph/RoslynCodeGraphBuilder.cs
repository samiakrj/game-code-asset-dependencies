using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeGraphExtractor;

internal static class RoslynCodeGraphBuilder
{
    private static readonly SymbolDisplayFormat FullyQualifiedFormat = SymbolDisplayFormat.FullyQualifiedFormat;

    internal static CodeGraph BuildCodeGraph(
        IReadOnlyList<CSharpCompilation> compilations,
        string unityProjectRootPath,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<CSharpCompilation, AssemblyResults>? storedResults = null)
    {
        // Trees are read in parallel. Merging in tree order keeps the result identical to a sequential read.
        var nodesById = new Dictionary<string, CodeNode>(StringComparer.Ordinal);
        var assemblyNodes = CollectByCompilation(compilations, unityProjectRootPath,
            compilation => storedResults?[compilation].Nodes,
            (compilation, nodes) => { if (storedResults is not null) storedResults[compilation].Nodes = nodes; },
            (compilation, syntaxTree) => CollectNodesFromSyntaxTree(compilation, syntaxTree, unityProjectRootPath, cancellationToken),
            cancellationToken);
        foreach (var node in assemblyNodes.SelectMany(nodes => nodes)) nodesById.TryAdd(node.Id, node);

        string? GetProjectTypeNodeId(ISymbol symbol)
        {
            if (symbol is not INamedTypeSymbol namedType || namedType.ContainingAssembly is null) return null;
            var codeNodeId = CreateTypeId(namedType.OriginalDefinition);
            return nodesById.ContainsKey(codeNodeId) ? codeNodeId : null;
        }

        IReadOnlyList<string> GetProjectTypeDeclarationFilePaths(ISymbol symbol)
        {
            var codeNodeId = GetProjectTypeNodeId(symbol);
            return codeNodeId is null ? [] : nodesById[codeNodeId].Declarations
                .Select(declaration => declaration.FilePath)
                .Distinct(UnityProjectPaths.ProjectPathComparer).ToArray();
        }

        var dependencyEdges = RoslynDependencyCollector.CollectDependencyEdges(
            compilations, unityProjectRootPath, GetProjectTypeNodeId,
            GetProjectTypeDeclarationFilePaths, cancellationToken, storedResults);
        return new CodeGraph(1,
            nodesById.Values.OrderBy(node => node.Id, StringComparer.Ordinal).ToArray(),
            dependencyEdges.Edges.OrderBy(edge => edge.SourceNodeId, StringComparer.Ordinal)
                .ThenBy(edge => edge.TargetNodeId, StringComparer.Ordinal)
                .ThenBy(edge => edge.Relationship, StringComparer.Ordinal).ToArray(),
            dependencyEdges.FileEdges.OrderBy(edge => edge.SourceFilePath, StringComparer.Ordinal)
                .ThenBy(edge => edge.TargetFilePath, StringComparer.Ordinal)
                .ThenBy(edge => edge.Relationship, StringComparer.Ordinal).ToArray());
    }

    /// <summary>
    /// Collects items from the project trees of each compilation, in compilation and tree order.
    /// Trees of compilations without stored items run in parallel. Stored items replace the work for their compilation.
    /// </summary>
    internal static IReadOnlyList<T>[] CollectByCompilation<T>(
        IReadOnlyList<CSharpCompilation> compilations, string unityProjectRootPath,
        Func<CSharpCompilation, IReadOnlyList<T>?> getStoredItems, Action<CSharpCompilation, IReadOnlyList<T>> storeItems,
        Func<CSharpCompilation, SyntaxTree, IEnumerable<T>> collectTree, CancellationToken cancellationToken)
    {
        var stored = compilations.Select(getStoredItems).ToArray();
        var pendingTrees = GetProjectSyntaxTrees(
            compilations.Where((_, index) => stored[index] is null).ToArray(), unityProjectRootPath);
        var treeItems = ParallelWork.Map(pendingTrees, cancellationToken,
            pending => collectTree(pending.Compilation, pending.SyntaxTree).ToArray());
        var collected = compilations.Where((_, index) => stored[index] is null).ToDictionary(c => c, _ => new List<T>());
        for (var treeIndex = 0; treeIndex < pendingTrees.Length; treeIndex++)
            collected[pendingTrees[treeIndex].Compilation].AddRange(treeItems[treeIndex]);
        foreach (var (compilation, items) in collected) storeItems(compilation, items);
        return compilations.Select((compilation, index) => stored[index] ?? collected[compilation]).ToArray();
    }

    /// <summary>Lists project syntax trees in compilation and tree order.</summary>
    internal static (CSharpCompilation Compilation, SyntaxTree SyntaxTree)[] GetProjectSyntaxTrees(
        IReadOnlyList<CSharpCompilation> compilations, string unityProjectRootPath) =>
        compilations.SelectMany(compilation => compilation.SyntaxTrees
                .Where(syntaxTree => UnityProjectPaths.IsProjectSourceFile(syntaxTree.FilePath, unityProjectRootPath))
                .Select(syntaxTree => (compilation, syntaxTree)))
            .ToArray();

    private static List<CodeNode> CollectNodesFromSyntaxTree(
        CSharpCompilation compilation, SyntaxTree syntaxTree, string unityProjectRootPath, CancellationToken cancellationToken)
    {
        var nodes = new List<CodeNode>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var semanticModel = compilation.GetSemanticModel(syntaxTree);
        foreach (var declaration in syntaxTree.GetRoot(cancellationToken).DescendantNodes())
        {
            INamedTypeSymbol? namedType = declaration switch
            {
                BaseTypeDeclarationSyntax typeDeclaration =>
                    semanticModel.GetDeclaredSymbol(typeDeclaration) as INamedTypeSymbol,
                DelegateDeclarationSyntax delegateDeclaration =>
                    semanticModel.GetDeclaredSymbol(delegateDeclaration) as INamedTypeSymbol,
                _ => null
            };
            if (namedType is null) continue;
            var codeNodeId = CreateTypeId(namedType.OriginalDefinition);
            if (!seenIds.Add(codeNodeId)) continue;
            var declarationLocations = GetProjectDeclarationLocations(namedType, unityProjectRootPath);
            if (declarationLocations.Length == 0)
                throw new InvalidOperationException($"Project type '{namedType}' has no included source declaration.");
            nodes.Add(new CodeNode(codeNodeId, namedType.Name,
                namedType.ToDisplayString(FullyQualifiedFormat), GetNodeKind(namedType), declarationLocations));
        }
        return nodes;
    }

    private static string GetNodeKind(INamedTypeSymbol namedType) => namedType.TypeKind switch
    {
        TypeKind.Class when namedType.IsRecord => "Record",
        TypeKind.Class => "Class",
        TypeKind.Interface => "Interface",
        TypeKind.Struct when namedType.IsRecord => "RecordStruct",
        TypeKind.Struct => "Struct",
        TypeKind.Enum => "Enum",
        TypeKind.Delegate => "Delegate",
        _ => throw new NotSupportedException($"Unsupported project type kind: {namedType.TypeKind}")
    };

    private static CodeDeclaration[] GetProjectDeclarationLocations(ISymbol symbol, string unityProjectRootPath) =>
        symbol.Locations.Where(location => location.IsInSource
                && UnityProjectPaths.IsProjectSourceFile(
                    location.SourceTree?.FilePath ?? string.Empty, unityProjectRootPath))
            .Select(location => new CodeDeclaration(
                UnityProjectPaths.ToProjectRelativePath(unityProjectRootPath, location.SourceTree!.FilePath),
                location.GetLineSpan().StartLinePosition.Line + 1))
            .Distinct()
            .OrderBy(location => location.FilePath, StringComparer.Ordinal)
            .ThenBy(location => location.Line).ToArray();

    internal static string CreateTypeId(INamedTypeSymbol namedType)
    {
        var declarationId = namedType.GetDocumentationCommentId()
            ?? throw new InvalidOperationException($"Project type '{namedType}' has no declaration ID.");
        return $"UnityAssembly:{namedType.ContainingAssembly.Identity.Name}::{declarationId}";
    }
}
