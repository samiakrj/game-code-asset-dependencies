using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace CodeGraphExtractor;

internal static class RoslynCodeAssetReferenceCollector
{
    internal static (IReadOnlyList<SerializedCodeField> Fields, IReadOnlyList<CodeAssetLoadReference> References) CollectAssetReferences(
        IReadOnlyList<CSharpCompilation> compilations, string unityProjectRootPath,
        Func<ISymbol, string?> getProjectTypeNodeId, CancellationToken cancellationToken)
    {
        var fieldsByTypeAndName = new Dictionary<(string Type, string Name), SerializedCodeField>();
        var assetReferences = new HashSet<CodeAssetLoadReference>();
        foreach (var compilation in compilations)
            CollectCompilationReferences(compilation, unityProjectRootPath, getProjectTypeNodeId,
                fieldsByTypeAndName, assetReferences, cancellationToken);
        return (fieldsByTypeAndName.Values.OrderBy(field => field.CodeNodeId, StringComparer.Ordinal)
                .ThenBy(field => field.FieldName, StringComparer.Ordinal).ToArray(),
            assetReferences.OrderBy(reference => reference.CodeNodeId, StringComparer.Ordinal)
                .ThenBy(reference => reference.Location.FilePath, StringComparer.Ordinal)
                .ThenBy(reference => reference.Location.Line).ThenBy(reference => reference.Location.Column)
                .ThenBy(reference => reference.Api, StringComparer.Ordinal).ToArray());
    }

    private static void CollectCompilationReferences(CSharpCompilation compilation, string unityProjectRootPath,
        Func<ISymbol, string?> getProjectTypeNodeId, Dictionary<(string Type, string Name), SerializedCodeField> fieldsByTypeAndName,
        HashSet<CodeAssetLoadReference> assetReferences, CancellationToken cancellationToken)
    {
        var unityApiTypes = (
            ObjectType: FindUnityMetadataType(compilation, "UnityEngine.Object", "UnityEngine.CoreModule", "UnityEngine"),
            ResourcesType: FindUnityMetadataType(compilation, "UnityEngine.Resources", "UnityEngine.CoreModule", "UnityEngine"),
            AssetDatabaseType: FindUnityMetadataType(compilation, "UnityEditor.AssetDatabase", "UnityEditor.CoreModule", "UnityEditor"));
        foreach (var syntaxTree in compilation.SyntaxTrees)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!UnityProjectPaths.IsSourceFileUnderAssets(syntaxTree.FilePath, unityProjectRootPath)) continue;
            CollectSyntaxTreeReferences(compilation.GetSemanticModel(syntaxTree), syntaxTree, unityProjectRootPath,
                getProjectTypeNodeId, unityApiTypes, fieldsByTypeAndName, assetReferences, cancellationToken);
        }
    }

    private static void CollectSyntaxTreeReferences(SemanticModel semanticModel, SyntaxTree syntaxTree, string unityProjectRootPath,
        Func<ISymbol, string?> getProjectTypeNodeId,
        (INamedTypeSymbol? ObjectType, INamedTypeSymbol? ResourcesType, INamedTypeSymbol? AssetDatabaseType) unityApiTypes,
        Dictionary<(string Type, string Name), SerializedCodeField> fieldsByTypeAndName,
        HashSet<CodeAssetLoadReference> assetReferences, CancellationToken cancellationToken)
    {
        foreach (var syntaxNode in syntaxTree.GetRoot(cancellationToken).DescendantNodes())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (syntaxNode is BaseTypeDeclarationSyntax typeDeclaration)
                CollectSerializedFields(semanticModel, typeDeclaration, unityApiTypes.ObjectType, unityProjectRootPath,
                    getProjectTypeNodeId, fieldsByTypeAndName, cancellationToken);
            if (syntaxNode is not InvocationExpressionSyntax invocationSyntax) continue;
            var loadReference = TryCreateAssetLoadReference(semanticModel, invocationSyntax, unityProjectRootPath,
                getProjectTypeNodeId, unityApiTypes.ResourcesType, unityApiTypes.AssetDatabaseType, cancellationToken);
            if (loadReference is not null) assetReferences.Add(loadReference);
        }
    }

    private static void CollectSerializedFields(SemanticModel semanticModel, BaseTypeDeclarationSyntax typeDeclaration,
        INamedTypeSymbol? unityObjectType, string unityProjectRootPath, Func<ISymbol, string?> getProjectTypeNodeId,
        Dictionary<(string Type, string Name), SerializedCodeField> fieldsByTypeAndName, CancellationToken cancellationToken)
    {
        if (semanticModel.GetDeclaredSymbol(typeDeclaration, cancellationToken) is not INamedTypeSymbol declaredType
            || getProjectTypeNodeId(declaredType) is not { } typeNodeId) return;
        foreach (var fieldSymbol in declaredType.GetMembers().OfType<IFieldSymbol>())
        {
            if (!IsSerializedObjectField(fieldSymbol, unityObjectType)) continue;
            var fieldLocation = fieldSymbol.Locations.FirstOrDefault(location => location.IsInSource
                && UnityProjectPaths.IsSourceFileUnderAssets(location.SourceTree!.FilePath, unityProjectRootPath));
            if (fieldLocation is null) continue;
            fieldsByTypeAndName.TryAdd((typeNodeId, fieldSymbol.Name),
                new SerializedCodeField(typeNodeId, fieldSymbol.Name, CreateCodeAssetSourceLocation(fieldLocation, unityProjectRootPath)));
        }
    }

    private static CodeAssetLoadReference? TryCreateAssetLoadReference(SemanticModel semanticModel, InvocationExpressionSyntax invocationSyntax,
        string unityProjectRootPath, Func<ISymbol, string?> getProjectTypeNodeId, INamedTypeSymbol? resourcesType,
        INamedTypeSymbol? assetDatabaseType, CancellationToken cancellationToken)
    {
        // Binding every invocation is the expensive part on large projects; only candidate names are bound.
        if (GetInvokedMethodName(invocationSyntax) is not ("Load" or "LoadAsync" or "LoadAll" or "LoadAssetAtPath")) return null;
        if (semanticModel.GetOperation(invocationSyntax, cancellationToken) is not IInvocationOperation invocationOperation) return null;
        var apiName = GetAssetLoadApiName(invocationOperation.TargetMethod, resourcesType, assetDatabaseType);
        if (apiName is null) return null;
        var containingMember = GetNamedContainingMember(semanticModel.GetEnclosingSymbol(invocationSyntax.SpanStart, cancellationToken));
        var sourceNodeId = containingMember?.ContainingType is { } sourceType ? getProjectTypeNodeId(sourceType) : null;
        if (sourceNodeId is null) return null;
        var pathArgument = invocationOperation.Arguments.FirstOrDefault(argument => argument.Parameter?.Ordinal == 0);
        var constantPath = pathArgument?.Value.ConstantValue ?? default;
        var lookupKey = constantPath.HasValue ? constantPath.Value as string : null;
        var (requestedType, hasDynamicTypeFilter) = GetRequestedAssetType(invocationOperation);
        return new CodeAssetLoadReference(sourceNodeId, apiName, lookupKey,
            containingMember!.GetDocumentationCommentId() ?? containingMember.ToDisplayString(),
            CreateCodeAssetSourceLocation(invocationSyntax.GetLocation(), unityProjectRootPath), requestedType, hasDynamicTypeFilter);
    }

    private static string? GetInvokedMethodName(InvocationExpressionSyntax invocationSyntax) => invocationSyntax.Expression switch
    {
        MemberAccessExpressionSyntax memberAccess => memberAccess.Name.Identifier.ValueText,
        MemberBindingExpressionSyntax memberBinding => memberBinding.Name.Identifier.ValueText,
        SimpleNameSyntax simpleName => simpleName.Identifier.ValueText,
        _ => null
    };

    // Lambdas and local functions have no declaration ID; report the member that declares them.
    private static ISymbol? GetNamedContainingMember(ISymbol? enclosingSymbol)
    {
        while (enclosingSymbol is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction or MethodKind.LocalFunction })
            enclosingSymbol = enclosingSymbol.ContainingSymbol;
        return enclosingSymbol;
    }

    private static string? GetAssetLoadApiName(IMethodSymbol methodSymbol, INamedTypeSymbol? resourcesType, INamedTypeSymbol? assetDatabaseType)
    {
        if (!methodSymbol.IsStatic || methodSymbol.Parameters.Length == 0
            || methodSymbol.Parameters[0].Type.SpecialType != SpecialType.System_String) return null;
        if (resourcesType is not null && SymbolEqualityComparer.Default.Equals(methodSymbol.ContainingType, resourcesType))
            return methodSymbol.Name switch
            {
                "Load" => CodeAssetLoadApis.ResourcesLoad,
                "LoadAsync" => CodeAssetLoadApis.ResourcesLoadAsync,
                "LoadAll" => CodeAssetLoadApis.ResourcesLoadAll,
                _ => null
            };
        return assetDatabaseType is not null && methodSymbol.Name == "LoadAssetAtPath"
            && SymbolEqualityComparer.Default.Equals(methodSymbol.ContainingType, assetDatabaseType) ? CodeAssetLoadApis.AssetDatabaseLoadAssetAtPath : null;
    }

    private static INamedTypeSymbol? FindUnityMetadataType(CSharpCompilation compilation, string metadataName, params string[] assemblyNames)
    {
        var namedType = compilation.GetTypeByMetadataName(metadataName);
        // Source lookalikes and user assemblies must not be classified as Unity APIs.
        return namedType is not null && namedType.DeclaringSyntaxReferences.Length == 0
            && assemblyNames.Contains(namedType.ContainingAssembly.Identity.Name, StringComparer.Ordinal) ? namedType : null;
    }

    private static bool IsSerializedObjectField(IFieldSymbol fieldSymbol, INamedTypeSymbol? unityObjectType)
    {
        if (unityObjectType is null || fieldSymbol.IsStatic || fieldSymbol.IsConst || fieldSymbol.IsReadOnly) return false;
        var attributeNames = fieldSymbol.GetAttributes().Select(attribute => attribute.AttributeClass?.ToDisplayString()).ToArray();
        if (attributeNames.Contains("System.NonSerializedAttribute")) return false;
        if (fieldSymbol.DeclaredAccessibility != Accessibility.Public && !attributeNames.Contains("UnityEngine.SerializeField")) return false;
        ITypeSymbol fieldType = fieldSymbol.Type;
        if (fieldType is IArrayTypeSymbol arrayType)
        {
            if (arrayType.Rank != 1) return false;
            fieldType = arrayType.ElementType;
        }
        else if (fieldType is INamedTypeSymbol { IsGenericType: true } listType
            && listType.OriginalDefinition.ToDisplayString() == "System.Collections.Generic.List<T>") fieldType = listType.TypeArguments[0];
        for (var currentType = fieldType as INamedTypeSymbol; currentType is not null; currentType = currentType.BaseType)
            if (SymbolEqualityComparer.Default.Equals(currentType, unityObjectType)) return true;
        return false;
    }

    private static (string? Type, bool Dynamic) GetRequestedAssetType(IInvocationOperation invocationOperation)
    {
        if (invocationOperation.TargetMethod.IsGenericMethod)
            return ResolveAssetTypeFilter(invocationOperation.TargetMethod.TypeArguments[0]);
        var typeArgument = invocationOperation.Arguments.FirstOrDefault(argument => argument.Parameter?.Ordinal == 1);
        if (typeArgument is null) return (null, false);
        var typeArgumentValue = typeArgument.Value;
        while (typeArgumentValue is IConversionOperation conversionOperation) typeArgumentValue = conversionOperation.Operand;
        return typeArgumentValue is ITypeOfOperation typeOfOperation ? ResolveAssetTypeFilter(typeOfOperation.TypeOperand) : (null, true);
    }

    private static (string? Type, bool Dynamic) ResolveAssetTypeFilter(ITypeSymbol requestedType)
    {
        if (requestedType is not INamedTypeSymbol namedType || namedType.IsUnboundGenericType
            || namedType.TypeArguments.Any(typeArgument => typeArgument.TypeKind == TypeKind.TypeParameter)) return (null, true);
        return (GetLoadableTypeIdentity(namedType), false);
    }

    private static string GetLoadableTypeIdentity(INamedTypeSymbol namedType) =>
        namedType.ContainingAssembly.Identity.Name + "::" + GetMetadataTypeName(namedType.OriginalDefinition);

    private static string GetMetadataTypeName(INamedTypeSymbol namedType) => namedType.ContainingType is not null
        ? GetMetadataTypeName(namedType.ContainingType) + "+" + namedType.MetadataName
        : (namedType.ContainingNamespace.IsGlobalNamespace ? "" : namedType.ContainingNamespace.ToDisplayString() + ".") + namedType.MetadataName;

    private static CodeAssetSourceLocation CreateCodeAssetSourceLocation(Location sourceLocation, string unityProjectRootPath)
    {
        var lineSpan = sourceLocation.GetLineSpan();
        return new CodeAssetSourceLocation(UnityProjectPaths.ToProjectRelativePath(unityProjectRootPath, sourceLocation.SourceTree!.FilePath),
            lineSpan.StartLinePosition.Line + 1, lineSpan.StartLinePosition.Character + 1);
    }
}
