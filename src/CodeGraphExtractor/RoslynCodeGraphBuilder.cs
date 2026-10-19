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
        CancellationToken cancellationToken)
    {
        var nodesById = new Dictionary<string, CodeNode>(StringComparer.Ordinal);
        foreach (var compilation in compilations)
        {
            foreach (var syntaxTree in compilation.SyntaxTrees)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!UnityProjectPaths.IsSourceFileUnderAssets(syntaxTree.FilePath, unityProjectRootPath)) continue;
                CollectNodesFromSyntaxTree(
                    compilation, syntaxTree, unityProjectRootPath, nodesById, cancellationToken);
            }
        }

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
            GetProjectTypeDeclarationFilePaths, cancellationToken);
        return new CodeGraph(1,
            nodesById.Values.OrderBy(node => node.Id, StringComparer.Ordinal).ToArray(),
            dependencyEdges.Edges.OrderBy(edge => edge.SourceNodeId, StringComparer.Ordinal)
                .ThenBy(edge => edge.TargetNodeId, StringComparer.Ordinal)
                .ThenBy(edge => edge.Relationship, StringComparer.Ordinal).ToArray(),
            dependencyEdges.FileEdges.OrderBy(edge => edge.SourceFilePath, StringComparer.Ordinal)
                .ThenBy(edge => edge.TargetFilePath, StringComparer.Ordinal)
                .ThenBy(edge => edge.Relationship, StringComparer.Ordinal).ToArray());
    }

    private static void CollectNodesFromSyntaxTree(
        CSharpCompilation compilation, SyntaxTree syntaxTree, string unityProjectRootPath,
        IDictionary<string, CodeNode> nodesById, CancellationToken cancellationToken)
    {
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
            if (nodesById.ContainsKey(codeNodeId)) continue;
            var declarationLocations = GetProjectDeclarationLocations(namedType, unityProjectRootPath);
            if (declarationLocations.Length == 0)
                throw new InvalidOperationException($"Project type '{namedType}' has no included source declaration.");
            nodesById.Add(codeNodeId, new CodeNode(codeNodeId, namedType.Name,
                namedType.ToDisplayString(FullyQualifiedFormat), GetNodeKind(namedType), declarationLocations));
        }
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
                && UnityProjectPaths.IsSourceFileUnderAssets(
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
