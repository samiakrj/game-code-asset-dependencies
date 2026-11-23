using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace CodeGraphExtractor;

internal static class RoslynDependencyCollector
{
    internal static (IReadOnlyList<CodeEdge> Edges, IReadOnlyList<CodeFileEdge> FileEdges) CollectDependencyEdges(
        IReadOnlyList<CSharpCompilation> compilations,
        string unityProjectRootPath,
        Func<ISymbol, string?> getProjectTypeNodeId,
        Func<ISymbol, IReadOnlyList<string>> getProjectTypeDeclarationFilePaths,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<CSharpCompilation, AssemblyResults>? storedResults = null)
    {
        var methodDeclarationFilePaths = new ConcurrentDictionary<IMethodSymbol, IReadOnlyList<string>>(
            SymbolEqualityComparer.Default);
        // Each tree collects its own edges in parallel. Merging in tree order keeps the first edge that a sequential read keeps.
        var assemblyEdges = RoslynCodeGraphBuilder.CollectByCompilation(compilations, unityProjectRootPath,
            compilation => storedResults?[compilation].Dependencies,
            (compilation, edges) => { if (storedResults is not null) storedResults[compilation].Dependencies = edges; },
            (compilation, syntaxTree) =>
            {
                var treeTypeEdges = new Dictionary<(string Source, string Target, string Relationship), CodeEdge>();
                var treeFileEdges = new Dictionary<(string Source, string Target, string Relationship), CodeFileEdge>(
                    FileEdgeKeyComparer.Instance);
                CollectDependenciesFromSyntaxTree(
                    compilation, syntaxTree, unityProjectRootPath,
                    getProjectTypeNodeId, getProjectTypeDeclarationFilePaths,
                    methodDeclarationFilePaths, treeTypeEdges, treeFileEdges,
                    cancellationToken);
                return treeTypeEdges.Values.Select(edge => ((CodeEdge?)edge, (CodeFileEdge?)null))
                    .Concat(treeFileEdges.Values.Select(edge => ((CodeEdge?)null, (CodeFileEdge?)edge)));
            },
            cancellationToken);
        var typeEdgesByKey = new Dictionary<(string Source, string Target, string Relationship), CodeEdge>();
        var fileEdgesByKey = new Dictionary<(string Source, string Target, string Relationship), CodeFileEdge>(
            FileEdgeKeyComparer.Instance);
        foreach (var (edge, fileEdge) in assemblyEdges.SelectMany(edges => edges))
        {
            if (edge is not null) typeEdgesByKey.TryAdd((edge.SourceNodeId, edge.TargetNodeId, edge.Relationship), edge);
            if (fileEdge is not null)
                fileEdgesByKey.TryAdd((fileEdge.SourceFilePath, fileEdge.TargetFilePath, fileEdge.Relationship), fileEdge);
        }
        return (typeEdgesByKey.Values.ToArray(), fileEdgesByKey.Values.ToArray());
    }

    private static void CollectDependenciesFromSyntaxTree(
        CSharpCompilation compilation, SyntaxTree syntaxTree, string unityProjectRootPath,
        Func<ISymbol, string?> getProjectTypeNodeId,
        Func<ISymbol, IReadOnlyList<string>> getProjectTypeDeclarationFilePaths,
        ConcurrentDictionary<IMethodSymbol, IReadOnlyList<string>> methodDeclarationFilePaths,
        Dictionary<(string Source, string Target, string Relationship), CodeEdge> typeEdgesByKey,
        Dictionary<(string Source, string Target, string Relationship), CodeFileEdge> fileEdgesByKey,
        CancellationToken cancellationToken)
    {
        var sourceFilePath = UnityProjectPaths.ToProjectRelativePath(unityProjectRootPath, syntaxTree.FilePath);
        var semanticModel = compilation.GetSemanticModel(syntaxTree);
        var syntaxRoot = syntaxTree.GetRoot(cancellationToken);
        CollectInheritanceAndImplementationEdges(syntaxRoot, semanticModel, sourceFilePath,
            getProjectTypeNodeId, getProjectTypeDeclarationFilePaths, typeEdgesByKey, fileEdgesByKey);
        CollectTypeReferenceEdges(syntaxRoot, semanticModel, sourceFilePath,
            getProjectTypeNodeId, getProjectTypeDeclarationFilePaths, typeEdgesByKey, fileEdgesByKey);
        CollectMethodCallEdges(
            syntaxRoot, semanticModel, unityProjectRootPath, sourceFilePath,
            getProjectTypeNodeId, getProjectTypeDeclarationFilePaths,
            methodDeclarationFilePaths, typeEdgesByKey, fileEdgesByKey);
        CollectObjectCreationEdges(
            syntaxRoot, semanticModel, unityProjectRootPath, sourceFilePath,
            getProjectTypeNodeId, getProjectTypeDeclarationFilePaths,
            methodDeclarationFilePaths, typeEdgesByKey, fileEdgesByKey);
    }

    private static void CollectInheritanceAndImplementationEdges(
        SyntaxNode syntaxRoot,
        SemanticModel semanticModel,
        string sourceFilePath,
        Func<ISymbol, string?> getProjectTypeNodeId,
        Func<ISymbol, IReadOnlyList<string>> getProjectTypeDeclarationFilePaths,
        Dictionary<(string Source, string Target, string Relationship), CodeEdge> typeEdgesByKey,
        Dictionary<(string Source, string Target, string Relationship), CodeFileEdge> fileEdgesByKey)
    {
        foreach (var declaration in syntaxRoot.DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
        {
            if (declaration.BaseList is null
                || semanticModel.GetDeclaredSymbol(declaration) is not INamedTypeSymbol sourceTypeSymbol
                || !TryGetNodeId(sourceTypeSymbol, getProjectTypeNodeId, out var sourceNodeId))
            {
                continue;
            }

            foreach (var baseTypeSyntax in declaration.BaseList.Types)
            {
                var targetTypeSymbol = semanticModel.GetTypeInfo(baseTypeSyntax.Type).Type as INamedTypeSymbol;
                if (targetTypeSymbol is null
                    || !TryGetNodeId(targetTypeSymbol, getProjectTypeNodeId, out var targetNodeId))
                {
                    continue;
                }

                var relationship = targetTypeSymbol.TypeKind == TypeKind.Interface
                    && sourceTypeSymbol.TypeKind != TypeKind.Interface
                    ? CodeRelationships.Implements
                    : CodeRelationships.Inherits;
                AddTypeAndFileDependencyEdges(
                    typeEdgesByKey, fileEdgesByKey, sourceNodeId, targetNodeId,
                    relationship, sourceFilePath,
                    getProjectTypeDeclarationFilePaths(targetTypeSymbol.OriginalDefinition));
            }
        }
    }

    private static void CollectTypeReferenceEdges(
        SyntaxNode syntaxRoot,
        SemanticModel semanticModel,
        string sourceFilePath,
        Func<ISymbol, string?> getProjectTypeNodeId,
        Func<ISymbol, IReadOnlyList<string>> getProjectTypeDeclarationFilePaths,
        Dictionary<(string Source, string Target, string Relationship), CodeEdge> typeEdgesByKey,
        Dictionary<(string Source, string Target, string Relationship), CodeFileEdge> fileEdgesByKey)
    {
        foreach (var typeSyntax in syntaxRoot.DescendantNodes().OfType<TypeSyntax>())
        {
            if (IsBaseListTypeWithoutTypeArgument(typeSyntax))
            {
                continue;
            }

            var sourceNodeId = GetContainingProjectTypeNodeId(typeSyntax, semanticModel, getProjectTypeNodeId);
            var referencedTypeSymbol = ResolveReferencedType(typeSyntax, semanticModel);

            if (sourceNodeId is null || referencedTypeSymbol is null || referencedTypeSymbol.TypeKind == TypeKind.Error)
            {
                continue;
            }

            foreach (var referencedType in EnumerateReferencedTypes(referencedTypeSymbol))
            {
                if (TryGetNodeId(referencedType, getProjectTypeNodeId, out var targetNodeId))
                {
                    AddTypeAndFileDependencyEdges(
                        typeEdgesByKey, fileEdgesByKey, sourceNodeId, targetNodeId,
                        CodeRelationships.ReferencesType, sourceFilePath,
                        getProjectTypeDeclarationFilePaths(referencedType.OriginalDefinition));
                }
            }
        }
    }

    private static ITypeSymbol? ResolveReferencedType(TypeSyntax typeSyntax, SemanticModel semanticModel)
    {
        var resolvedTypeSymbol = semanticModel.GetTypeInfo(typeSyntax).Type;
        if (resolvedTypeSymbol is not null) return resolvedTypeSymbol;
        if (typeSyntax.Parent is not AttributeSyntax attributeSyntax || attributeSyntax.Name != typeSyntax)
            return null;
        return semanticModel.GetSymbolInfo(attributeSyntax).Symbol switch
        {
            IMethodSymbol constructor => constructor.ContainingType,
            INamedTypeSymbol attributeType => attributeType,
            _ => null
        };
    }

    private static bool IsBaseListTypeWithoutTypeArgument(TypeSyntax typeSyntax)
    {
        var baseTypeSyntax = typeSyntax.AncestorsAndSelf().OfType<BaseTypeSyntax>().FirstOrDefault();
        if (baseTypeSyntax is null)
        {
            return false;
        }

        for (SyntaxNode? node = typeSyntax; node is not null && node != baseTypeSyntax.Type; node = node.Parent)
        {
            if (node.Parent is TypeArgumentListSyntax)
            {
                return false;
            }
        }

        return true;
    }

    private static IEnumerable<INamedTypeSymbol> EnumerateReferencedTypes(ITypeSymbol typeSymbol)
    {
        switch (typeSymbol)
        {
            case IArrayTypeSymbol arrayType:
                foreach (var elementType in EnumerateReferencedTypes(arrayType.ElementType))
                {
                    yield return elementType;
                }

                break;
            case IPointerTypeSymbol pointerType:
                foreach (var pointedType in EnumerateReferencedTypes(pointerType.PointedAtType))
                {
                    yield return pointedType;
                }

                break;
            case INamedTypeSymbol namedType:
                yield return namedType.OriginalDefinition;
                if (namedType.ContainingType is not null)
                {
                    foreach (var containingType in EnumerateReferencedTypes(namedType.ContainingType))
                    {
                        yield return containingType;
                    }
                }

                foreach (var typeArgument in namedType.TypeArguments)
                {
                    foreach (var argumentType in EnumerateReferencedTypes(typeArgument))
                    {
                        yield return argumentType;
                    }
                }

                break;
            case IFunctionPointerTypeSymbol functionPointerType:
                foreach (var referencedType in EnumerateReferencedTypes(functionPointerType.Signature.ReturnType))
                {
                    yield return referencedType;
                }

                foreach (var parameter in functionPointerType.Signature.Parameters)
                {
                    foreach (var referencedType in EnumerateReferencedTypes(parameter.Type))
                    {
                        yield return referencedType;
                    }
                }

                break;
        }
    }

    private static void CollectMethodCallEdges(
        SyntaxNode syntaxRoot,
        SemanticModel semanticModel,
        string unityProjectRootPath,
        string sourceFilePath,
        Func<ISymbol, string?> getProjectTypeNodeId,
        Func<ISymbol, IReadOnlyList<string>> getProjectTypeDeclarationFilePaths,
        ConcurrentDictionary<IMethodSymbol, IReadOnlyList<string>> methodDeclarationFilePaths,
        Dictionary<(string Source, string Target, string Relationship), CodeEdge> typeEdgesByKey,
        Dictionary<(string Source, string Target, string Relationship), CodeFileEdge> fileEdgesByKey)
    {
        foreach (var invocationSyntax in syntaxRoot.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (semanticModel.GetOperation(invocationSyntax) is not IInvocationOperation invocationOperation)
            {
                continue;
            }

            if (invocationOperation.TargetMethod.MethodKind == MethodKind.DelegateInvoke)
            {
                continue;
            }

            var sourceNodeId = GetContainingProjectTypeNodeId(invocationSyntax, semanticModel, getProjectTypeNodeId);
            if (sourceNodeId is null
                || !TryGetTargetProjectTypeNodeId(
                    invocationOperation.TargetMethod, getProjectTypeNodeId, out var targetNodeId))
            {
                continue;
            }

            var targetMethod = invocationOperation.TargetMethod.PartialImplementationPart
                ?? invocationOperation.TargetMethod;
            var targetFilePaths = GetMethodDeclarationFilePaths(
                targetMethod, unityProjectRootPath, methodDeclarationFilePaths);
            if (targetFilePaths.Count == 0)
            {
                targetFilePaths = getProjectTypeDeclarationFilePaths(targetMethod.ContainingType.OriginalDefinition);
            }

            AddTypeAndFileDependencyEdges(
                typeEdgesByKey, fileEdgesByKey, sourceNodeId, targetNodeId,
                CodeRelationships.Calls, sourceFilePath, targetFilePaths);
        }
    }

    private static void CollectObjectCreationEdges(
        SyntaxNode syntaxRoot,
        SemanticModel semanticModel,
        string unityProjectRootPath,
        string sourceFilePath,
        Func<ISymbol, string?> getProjectTypeNodeId,
        Func<ISymbol, IReadOnlyList<string>> getProjectTypeDeclarationFilePaths,
        ConcurrentDictionary<IMethodSymbol, IReadOnlyList<string>> methodDeclarationFilePaths,
        Dictionary<(string Source, string Target, string Relationship), CodeEdge> typeEdgesByKey,
        Dictionary<(string Source, string Target, string Relationship), CodeFileEdge> fileEdgesByKey)
    {
        foreach (var objectCreationSyntax in syntaxRoot.DescendantNodes().Where(node =>
                     node is ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax))
        {
            if (semanticModel.GetOperation(objectCreationSyntax) is not IObjectCreationOperation objectCreationOperation
                || objectCreationOperation.Type is not INamedTypeSymbol createdType)
            {
                continue;
            }

            var sourceNodeId = GetContainingProjectTypeNodeId(
                objectCreationSyntax, semanticModel, getProjectTypeNodeId);
            if (sourceNodeId is null
                || !TryGetTargetProjectTypeNodeId(createdType, getProjectTypeNodeId, out var targetNodeId))
            {
                continue;
            }

            var targetFilePaths = objectCreationOperation.Constructor is null
                ? []
                : GetMethodDeclarationFilePaths(
                    objectCreationOperation.Constructor, unityProjectRootPath, methodDeclarationFilePaths);
            if (targetFilePaths.Count == 0)
            {
                targetFilePaths = getProjectTypeDeclarationFilePaths(createdType.OriginalDefinition);
            }

            AddTypeAndFileDependencyEdges(
                typeEdgesByKey, fileEdgesByKey, sourceNodeId, targetNodeId,
                CodeRelationships.Creates, sourceFilePath, targetFilePaths);
        }
    }

    private static IReadOnlyList<string> GetMethodDeclarationFilePaths(
        IMethodSymbol methodSymbol,
        string unityProjectRootPath,
        ConcurrentDictionary<IMethodSymbol, IReadOnlyList<string>> methodDeclarationFilePaths)
    {
        var targetMethod = methodSymbol.PartialImplementationPart ?? methodSymbol;
        return methodDeclarationFilePaths.GetOrAdd(targetMethod, method => method.DeclaringSyntaxReferences
            .Select(reference => reference.SyntaxTree.FilePath)
            .Where(filePath => UnityProjectPaths.IsProjectSourceFile(filePath, unityProjectRootPath))
            .Select(filePath => UnityProjectPaths.ToProjectRelativePath(unityProjectRootPath, filePath))
            .Distinct(UnityProjectPaths.ProjectPathComparer)
            .OrderBy(filePath => filePath, StringComparer.Ordinal)
            .ToArray());
    }

    private static string? GetContainingProjectTypeNodeId(
        SyntaxNode syntax,
        SemanticModel semanticModel,
        Func<ISymbol, string?> getProjectTypeNodeId)
    {
        foreach (var ancestor in syntax.AncestorsAndSelf())
        {
            ISymbol? symbol = ancestor switch
            {
                BaseTypeDeclarationSyntax declaration => semanticModel.GetDeclaredSymbol(declaration),
                DelegateDeclarationSyntax declaration => semanticModel.GetDeclaredSymbol(declaration),
                _ => null
            };

            if (symbol is not null && TryGetNodeId(symbol, getProjectTypeNodeId, out var id))
            {
                return id;
            }
        }

        return null;
    }

    private static bool TryGetNodeId(
        ISymbol symbol,
        Func<ISymbol, string?> getProjectTypeNodeId,
        out string nodeId)
    {
        nodeId = getProjectTypeNodeId(symbol)!;
        return nodeId is not null;
    }

    private static bool TryGetTargetProjectTypeNodeId(
        ISymbol symbol,
        Func<ISymbol, string?> getProjectTypeNodeId,
        out string nodeId)
    {
        if (symbol is IMethodSymbol methodSymbol)
        {
            symbol = methodSymbol.ContainingType;
        }

        return TryGetNodeId(symbol, getProjectTypeNodeId, out nodeId!);
    }

    private static void AddTypeAndFileDependencyEdges(
        Dictionary<(string Source, string Target, string Relationship), CodeEdge> typeEdgesByKey,
        Dictionary<(string Source, string Target, string Relationship), CodeFileEdge> fileEdgesByKey,
        string sourceNodeId,
        string targetNodeId,
        string relationship,
        string sourceFilePath,
        IReadOnlyList<string> targetFilePaths)
    {
        if (sourceNodeId != targetNodeId)
        {
            typeEdgesByKey.TryAdd((sourceNodeId, targetNodeId, relationship),
                new CodeEdge(sourceNodeId, targetNodeId, relationship));
        }

        foreach (var targetFilePath in targetFilePaths)
        {
            if (!UnityProjectPaths.ProjectPathComparer.Equals(sourceFilePath, targetFilePath))
            {
                fileEdgesByKey.TryAdd((sourceFilePath, targetFilePath, relationship),
                    new CodeFileEdge(sourceFilePath, targetFilePath, relationship));
            }
        }
    }

    private sealed class FileEdgeKeyComparer : IEqualityComparer<(string Source, string Target, string Relationship)>
    {
        internal static readonly FileEdgeKeyComparer Instance = new();

        public bool Equals((string Source, string Target, string Relationship) left,
            (string Source, string Target, string Relationship) right) =>
            UnityProjectPaths.ProjectPathComparer.Equals(left.Source, right.Source)
            && UnityProjectPaths.ProjectPathComparer.Equals(left.Target, right.Target)
            && StringComparer.Ordinal.Equals(left.Relationship, right.Relationship);

        public int GetHashCode((string Source, string Target, string Relationship) key) => HashCode.Combine(
            UnityProjectPaths.ProjectPathComparer.GetHashCode(key.Source),
            UnityProjectPaths.ProjectPathComparer.GetHashCode(key.Target),
            StringComparer.Ordinal.GetHashCode(key.Relationship));
    }
}
