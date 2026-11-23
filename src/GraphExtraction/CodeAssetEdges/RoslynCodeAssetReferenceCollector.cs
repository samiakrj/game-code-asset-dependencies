using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace CodeGraphExtractor;

internal static class RoslynCodeAssetReferenceCollector
{
    private static readonly HashSet<string> AssetLoadMethodNames = new(StringComparer.Ordinal)
        { "Load", "LoadAsync", "LoadAll", "LoadAssetAtPath", "LoadAsset", "LoadAssetAsync", "LoadAssetsAsync", "InstantiateAsync", "LoadScene", "LoadSceneAsync",
            "LoadAllAssets", "LoadAllAssetsAsync", "LoadAssetWithSubAssets", "LoadAssetWithSubAssetsAsync", "LoadFromFile", "LoadFromFileAsync" };
    internal static (IReadOnlyList<SerializedCodeField> Fields, IReadOnlyList<CodeAssetLoadReference> References) CollectAssetReferences(
        IReadOnlyList<CSharpCompilation> compilations, string unityProjectRootPath,
        Func<ISymbol, string?> getProjectTypeNodeId, CancellationToken cancellationToken,
        IReadOnlyDictionary<CSharpCompilation, AssemblyResults>? storedResults = null)
    {
        // The names only skip calls early. A call produces a reference only through its target method, which belongs to
        // the calling assembly or one that it references, so stored results stay valid when other assemblies change.
        var projectTrees = RoslynCodeGraphBuilder.GetProjectSyntaxTrees(compilations, unityProjectRootPath);
        var forwardingMethodNames = ParallelWork.Map(projectTrees, cancellationToken, source => source.SyntaxTree
                .GetRoot(cancellationToken).DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Where(method => (method.ExpressionBody?.Expression ?? (method.Body?.Statements is [ReturnStatementSyntax statement] ? statement.Expression : null))
                    is InvocationExpressionSyntax)
                .Select(method => method.Identifier.ValueText).ToArray())
            .SelectMany(names => names).ToHashSet(StringComparer.Ordinal);
        var unityApiTypesByCompilation = compilations.ToDictionary(compilation => compilation,
            compilation => FindUnityApiTypes(compilation, unityProjectRootPath));
        // Each tree collects its own results in parallel. Merging in tree order keeps the first field that a sequential read keeps.
        var assemblyResults = RoslynCodeGraphBuilder.CollectByCompilation(compilations, unityProjectRootPath,
            compilation => storedResults?[compilation].AssetReferences,
            (compilation, items) => { if (storedResults is not null) storedResults[compilation].AssetReferences = items; },
            (compilation, syntaxTree) =>
            {
                var treeFields = new Dictionary<(string Type, string Name), SerializedCodeField>();
                var treeReferences = new HashSet<CodeAssetLoadReference>();
                CollectSyntaxTreeReferences(compilation.GetSemanticModel(syntaxTree), syntaxTree, unityProjectRootPath,
                    getProjectTypeNodeId, unityApiTypesByCompilation[compilation], forwardingMethodNames, treeFields, treeReferences,
                    cancellationToken);
                return treeFields.Values.Select(field => ((SerializedCodeField?)field, (CodeAssetLoadReference?)null))
                    .Concat(treeReferences.Select(reference => ((SerializedCodeField?)null, (CodeAssetLoadReference?)reference)));
            },
            cancellationToken);
        var fieldsByTypeAndName = new Dictionary<(string Type, string Name), SerializedCodeField>();
        var assetReferences = new HashSet<CodeAssetLoadReference>();
        foreach (var (field, reference) in assemblyResults.SelectMany(items => items))
        {
            if (field is not null) fieldsByTypeAndName.TryAdd((field.CodeNodeId, field.FieldName), field);
            if (reference is not null) assetReferences.Add(reference);
        }
        return (fieldsByTypeAndName.Values.OrderBy(field => field.CodeNodeId, StringComparer.Ordinal)
                .ThenBy(field => field.FieldName, StringComparer.Ordinal).ToArray(),
            assetReferences.OrderBy(reference => reference.CodeNodeId, StringComparer.Ordinal)
                .ThenBy(reference => reference.Location.FilePath, StringComparer.Ordinal)
                .ThenBy(reference => reference.Location.Line).ThenBy(reference => reference.Location.Column)
                .ThenBy(reference => reference.Api, StringComparer.Ordinal).ToArray());
    }

    private static (INamedTypeSymbol? ObjectType, INamedTypeSymbol? ResourcesType, INamedTypeSymbol? AssetDatabaseType,
        INamedTypeSymbol? AddressablesType, INamedTypeSymbol? AssetReferenceType, INamedTypeSymbol? SceneManagerType, INamedTypeSymbol? AssetBundleType)
        FindUnityApiTypes(CSharpCompilation compilation, string unityProjectRootPath) => (
            ObjectType: FindUnityMetadataType(compilation, unityProjectRootPath, "UnityEngine.Object", "UnityEngine.CoreModule", "UnityEngine"),
            ResourcesType: FindUnityMetadataType(compilation, unityProjectRootPath, "UnityEngine.Resources", "UnityEngine.CoreModule", "UnityEngine"),
            AssetDatabaseType: FindUnityMetadataType(compilation, unityProjectRootPath, "UnityEditor.AssetDatabase", "UnityEditor.CoreModule", "UnityEditor"),
            AddressablesType: FindUnityMetadataType(compilation, unityProjectRootPath, "UnityEngine.AddressableAssets.Addressables", "Unity.Addressables"),
            AssetReferenceType: FindUnityMetadataType(compilation, unityProjectRootPath, "UnityEngine.AddressableAssets.AssetReference", "Unity.Addressables"),
            SceneManagerType: FindUnityMetadataType(compilation, unityProjectRootPath, "UnityEngine.SceneManagement.SceneManager", "UnityEngine.CoreModule", "UnityEngine"),
            AssetBundleType: FindUnityMetadataType(compilation, unityProjectRootPath, "UnityEngine.AssetBundle", "UnityEngine.AssetBundleModule", "UnityEngine"));

    private static void CollectSyntaxTreeReferences(SemanticModel semanticModel, SyntaxTree syntaxTree, string unityProjectRootPath,
        Func<ISymbol, string?> getProjectTypeNodeId,
        (INamedTypeSymbol? ObjectType, INamedTypeSymbol? ResourcesType, INamedTypeSymbol? AssetDatabaseType,
            INamedTypeSymbol? AddressablesType, INamedTypeSymbol? AssetReferenceType, INamedTypeSymbol? SceneManagerType, INamedTypeSymbol? AssetBundleType) unityApiTypes,
        IReadOnlySet<string> forwardingMethodNames,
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
            var invokedName = GetInvokedMethodName(invocationSyntax) ?? "";
            if (!AssetLoadMethodNames.Contains(invokedName) && !forwardingMethodNames.Contains(invokedName)) continue;
            var loadReference = TryCreateAssetLoadReference(semanticModel, invocationSyntax, unityProjectRootPath,
                getProjectTypeNodeId, unityApiTypes.ResourcesType, unityApiTypes.AssetDatabaseType,
                unityApiTypes.AddressablesType, unityApiTypes.AssetReferenceType, unityApiTypes.SceneManagerType, unityApiTypes.AssetBundleType, cancellationToken);
            if (loadReference is not null) assetReferences.Add(loadReference);
        }
    }

    private static string? GetInvokedMethodName(InvocationExpressionSyntax invocation) => invocation.Expression switch
    {
        MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
        MemberBindingExpressionSyntax member => member.Name.Identifier.ValueText,
        SimpleNameSyntax name => name.Identifier.ValueText,
        _ => null
    };

    private static void CollectSerializedFields(SemanticModel semanticModel, BaseTypeDeclarationSyntax typeDeclaration,
        INamedTypeSymbol? unityObjectType, string unityProjectRootPath, Func<ISymbol, string?> getProjectTypeNodeId,
        Dictionary<(string Type, string Name), SerializedCodeField> fieldsByTypeAndName, CancellationToken cancellationToken)
    {
        if (semanticModel.GetDeclaredSymbol(typeDeclaration, cancellationToken) is not INamedTypeSymbol declaredType
            || getProjectTypeNodeId(declaredType) is not { } typeNodeId) return;
        foreach (var fieldSymbol in declaredType.GetMembers().OfType<IFieldSymbol>())
        {
            if (!IsSerializedReferenceField(fieldSymbol, unityObjectType)) continue;
            var fieldLocation = fieldSymbol.Locations.FirstOrDefault(location => location.IsInSource
                && UnityProjectPaths.IsProjectSourceFile(location.SourceTree!.FilePath, unityProjectRootPath));
            if (fieldLocation is null) continue;
            fieldsByTypeAndName.TryAdd((typeNodeId, fieldSymbol.Name),
                new SerializedCodeField(typeNodeId, fieldSymbol.Name, CreateCodeAssetSourceLocation(fieldLocation, unityProjectRootPath)));
        }
    }

    private static CodeAssetLoadReference? TryCreateAssetLoadReference(SemanticModel semanticModel, InvocationExpressionSyntax invocationSyntax,
        string unityProjectRootPath, Func<ISymbol, string?> getProjectTypeNodeId, INamedTypeSymbol? resourcesType,
        INamedTypeSymbol? assetDatabaseType, INamedTypeSymbol? addressablesType, INamedTypeSymbol? assetReferenceType,
        INamedTypeSymbol? sceneManagerType, INamedTypeSymbol? assetBundleType,
        CancellationToken cancellationToken)
    {
        if (semanticModel.GetOperation(invocationSyntax, cancellationToken) is not IInvocationOperation invocationOperation) return null;
        var apiName = GetAssetLoadApiName(invocationOperation.TargetMethod, resourcesType, assetDatabaseType, addressablesType, assetReferenceType, sceneManagerType, assetBundleType);
        IReadOnlyDictionary<ISymbol, IOperation>? wrapperArguments = null;
        IReadOnlyDictionary<ISymbol, ITypeSymbol>? wrapperTypes = null;
        for (var remainingDepth = 8; apiName is null && remainingDepth > 0; remainingDepth--)
        {
            if (RoslynAssetKeyResolver.GetReturnedValue(invocationOperation.TargetMethod, semanticModel.Compilation) is not IInvocationOperation forwardedCall) return null;
            apiName = GetAssetLoadApiName(forwardedCall.TargetMethod, resourcesType, assetDatabaseType, addressablesType, assetReferenceType, sceneManagerType, assetBundleType);
            wrapperArguments = RoslynAssetKeyResolver.BindInvocationArguments(invocationOperation, wrapperArguments);
            wrapperTypes = RoslynAssetKeyResolver.BindInvocationTypeArguments(invocationOperation, wrapperTypes);
            invocationOperation = forwardedCall;
        }
        if (apiName is null) return null;
        var containingMember = GetNamedContainingMember(semanticModel.GetEnclosingSymbol(invocationSyntax.SpanStart, cancellationToken));
        var sourceNodeId = containingMember?.ContainingType is { } sourceType ? getProjectTypeNodeId(sourceType) : null;
        if (sourceNodeId is null) return null;
        var pathArgument = invocationOperation.Arguments.FirstOrDefault(argument => argument.Parameter?.Ordinal == 0);
        var isAssetReferenceCall = apiName.StartsWith("AssetReference.", StringComparison.Ordinal);
        var keyValue = isAssetReferenceCall ? invocationOperation.Instance : pathArgument?.Value;
        var usesBuildIndex = apiName.StartsWith("SceneManager.", StringComparison.Ordinal) && pathArgument?.Parameter?.Type.SpecialType == SpecialType.System_Int32;
        var buildIndex = usesBuildIndex ? RoslynAssetKeyResolver.ResolveInteger(keyValue, wrapperArguments) : null;
        var lookupKey = usesBuildIndex ? buildIndex?.ToString(System.Globalization.CultureInfo.InvariantCulture) : RoslynAssetKeyResolver.ResolveString(keyValue, wrapperArguments);
        var fieldLookup = RoslynAssetKeyResolver.GetFieldLookup(keyValue, getProjectTypeNodeId, wrapperArguments);
        var (requestedType, hasDynamicTypeFilter) = GetRequestedAssetType(invocationOperation, wrapperTypes);
        return new CodeAssetLoadReference(sourceNodeId, apiName, lookupKey,
            containingMember!.GetDocumentationCommentId() ?? containingMember.ToDisplayString(),
            CreateCodeAssetSourceLocation(invocationSyntax.GetLocation(), unityProjectRootPath), requestedType, hasDynamicTypeFilter, fieldLookup,
            CreateAddressableKeySet(invocationOperation, apiName, getProjectTypeNodeId, wrapperArguments),
            lookupKey is null && fieldLookup is null ? RoslynAssetKeyResolver.ResolveKeyPattern(keyValue, wrapperArguments) : null,
            UsesSceneBuildIndex: usesBuildIndex, SceneBuildIndex: buildIndex,
            BundleName: apiName.StartsWith("AssetBundle.", StringComparison.Ordinal) ? RoslynAssetKeyResolver.ResolveBundleName(invocationOperation.Instance, wrapperArguments) : null);
    }

    private static CodeAssetLoadKeySet? CreateAddressableKeySet(IInvocationOperation invocation, string api,
        Func<ISymbol, string?> getCodeNodeId, IReadOnlyDictionary<ISymbol, IOperation>? wrapperArguments)
    {
        if (api != CodeAssetLoadApis.AddressablesLoadAssetsAsync) return null;
        var mergeArgument = invocation.Arguments.FirstOrDefault(argument => argument.Parameter?.Type.ToDisplayString()
            == "UnityEngine.AddressableAssets.Addressables.MergeMode");
        if (mergeArgument is null) return null;
        var mergeMode = RoslynAssetKeyResolver.ResolveInteger(mergeArgument.Value, wrapperArguments);
        var keysValue = invocation.Arguments.FirstOrDefault(argument => argument.Parameter?.Ordinal == 0)?.Value;
        var keys = RoslynAssetKeyResolver.ResolveKeyCollection(keysValue, wrapperArguments);
        return keys is null
            ? new CodeAssetLoadKeySet(null, mergeMode, RoslynAssetKeyResolver.GetFieldLookup(keysValue, getCodeNodeId, wrapperArguments))
            : new CodeAssetLoadKeySet(keys.Select(key => new CodeAssetLoadKey(RoslynAssetKeyResolver.ResolveString(key, wrapperArguments),
                RoslynAssetKeyResolver.GetFieldLookup(key, getCodeNodeId, wrapperArguments))).ToArray(), mergeMode);
    }

    // Lambdas and local functions have no declaration ID; report the member that declares them.
    private static ISymbol? GetNamedContainingMember(ISymbol? enclosingSymbol)
    {
        while (enclosingSymbol is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction or MethodKind.LocalFunction })
            enclosingSymbol = enclosingSymbol.ContainingSymbol;
        return enclosingSymbol;
    }

    private static string? GetAssetLoadApiName(IMethodSymbol methodSymbol, INamedTypeSymbol? resourcesType,
        INamedTypeSymbol? assetDatabaseType, INamedTypeSymbol? addressablesType, INamedTypeSymbol? assetReferenceType,
        INamedTypeSymbol? sceneManagerType, INamedTypeSymbol? assetBundleType)
    {
        if (SymbolEqualityComparer.Default.Equals(methodSymbol.ContainingType, sceneManagerType) && methodSymbol.Name is "LoadScene" or "LoadSceneAsync")
            return "SceneManager." + methodSymbol.Name;
        if (SymbolEqualityComparer.Default.Equals(methodSymbol.ContainingType, assetBundleType)
            && methodSymbol.Name is "LoadAsset" or "LoadAssetAsync" or "LoadAllAssets" or "LoadAllAssetsAsync" or "LoadAssetWithSubAssets" or "LoadAssetWithSubAssetsAsync"
                or "LoadFromFile" or "LoadFromFileAsync") return "AssetBundle." + methodSymbol.Name;
        if (SymbolEqualityComparer.Default.Equals(methodSymbol.ContainingType, addressablesType)
            && methodSymbol.Name is "LoadAssetAsync" or "LoadAssetsAsync" or "InstantiateAsync" or "LoadSceneAsync")
            return "Addressables." + methodSymbol.Name;
        for (var containingType = methodSymbol.ContainingType; containingType is not null; containingType = containingType.BaseType)
            if (SymbolEqualityComparer.Default.Equals(containingType.OriginalDefinition, assetReferenceType)
                && methodSymbol.Name is "LoadAssetAsync" or "InstantiateAsync" or "LoadSceneAsync")
                return "AssetReference." + methodSymbol.Name;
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

    private static INamedTypeSymbol? FindUnityMetadataType(CSharpCompilation compilation, string unityProjectRootPath, string metadataName, params string[] assemblyNames)
    {
        var namedType = compilation.GetTypeByMetadataName(metadataName);
        // Source lookalikes and user assemblies must not be classified as Unity APIs.
        if (namedType is null || !assemblyNames.Contains(namedType.ContainingAssembly.Identity.Name, StringComparer.Ordinal)) return null;
        if (namedType.DeclaringSyntaxReferences.Length == 0) return namedType;
        // Addressables is compiled from package source, unlike the Editor's built-in engine DLLs.
        return namedType.ContainingAssembly.Name == "Unity.Addressables" && namedType.DeclaringSyntaxReferences.All(reference =>
        {
            return UnityProjectPaths.ToProjectRelativePath(unityProjectRootPath, reference.SyntaxTree.FilePath)
                .StartsWith("Packages/com.unity.addressables/", StringComparison.Ordinal);
        }) ? namedType : null;
    }

    private static bool IsSerializedReferenceField(IFieldSymbol fieldSymbol, INamedTypeSymbol? unityObjectType)
    {
        if (unityObjectType is null || fieldSymbol.IsStatic || fieldSymbol.IsConst || fieldSymbol.IsReadOnly) return false;
        var attributeNames = fieldSymbol.GetAttributes().Select(attribute => attribute.AttributeClass?.ToDisplayString()).ToArray();
        if (attributeNames.Contains("System.NonSerializedAttribute")) return false;
        if (fieldSymbol.DeclaredAccessibility != Accessibility.Public && !attributeNames.Contains("UnityEngine.SerializeField")
            && !attributeNames.Contains("UnityEngine.SerializeReference")) return false;
        ITypeSymbol fieldType = fieldSymbol.Type;
        if (fieldType is IArrayTypeSymbol arrayType)
        {
            if (arrayType.Rank != 1) return false;
            fieldType = arrayType.ElementType;
        }
        else if (fieldType is INamedTypeSymbol { IsGenericType: true } listType
            && listType.OriginalDefinition.ToDisplayString() == "System.Collections.Generic.List<T>") fieldType = listType.TypeArguments[0];
        if (fieldType.TypeKind == TypeKind.TypeParameter || fieldType.SpecialType == SpecialType.System_String) return true;
        if (fieldType is INamedTypeSymbol lazyType && lazyType.OriginalDefinition.ToDisplayString() == "UnityEngine.LazyLoadReference<T>") return true;
        if (fieldType.ToDisplayString() == "UnityEngine.AddressableAssets.AssetLabelReference" && fieldType.ContainingAssembly?.Name == "Unity.Addressables") return true;
        for (var currentType = fieldType as INamedTypeSymbol; currentType is not null; currentType = currentType.BaseType)
        {
            if (currentType.ToDisplayString() == "UnityEngine.AddressableAssets.AssetReference"
                && currentType.ContainingAssembly.Name == "Unity.Addressables") return true;
            if (SymbolEqualityComparer.Default.Equals(currentType, unityObjectType)) return true;
        }
        return false;
    }

    private static (string? Type, bool Dynamic) GetRequestedAssetType(IInvocationOperation invocationOperation,
        IReadOnlyDictionary<ISymbol, ITypeSymbol>? wrapperTypes)
    {
        if (invocationOperation.TargetMethod.IsGenericMethod)
            return ResolveAssetTypeFilter(invocationOperation.TargetMethod.TypeArguments[0], wrapperTypes);
        if (invocationOperation.TargetMethod.Name is "LoadAssetAsync" or "InstantiateAsync"
            && invocationOperation.Type is INamedTypeSymbol { TypeArguments: [var resultType] })
            return ResolveAssetTypeFilter(resultType, wrapperTypes);
        var typeArgument = invocationOperation.Arguments.FirstOrDefault(argument => argument.Parameter?.Type.ToDisplayString() == "System.Type");
        if (typeArgument is null) return (null, false);
        var typeArgumentValue = typeArgument.Value;
        while (typeArgumentValue is IConversionOperation conversionOperation) typeArgumentValue = conversionOperation.Operand;
        return typeArgumentValue is ITypeOfOperation typeOfOperation ? ResolveAssetTypeFilter(typeOfOperation.TypeOperand, wrapperTypes) : (null, true);
    }

    private static (string? Type, bool Dynamic) ResolveAssetTypeFilter(ITypeSymbol requestedType, IReadOnlyDictionary<ISymbol, ITypeSymbol>? wrapperTypes)
    {
        if (wrapperTypes?.TryGetValue(requestedType, out var resolvedType) == true) requestedType = resolvedType;
        // Variant interfaces can match other constructed types; exported identities cannot prove that conversion.
        if (requestedType is INamedTypeSymbol { TypeKind: TypeKind.Interface } interfaceType
            && interfaceType.TypeParameters.Any(parameter => parameter.Variance != VarianceKind.None)) return (null, true);
        var identity = GetLoadableTypeIdentity(requestedType, wrapperTypes);
        return (identity, identity is null);
    }

    private static string? GetLoadableTypeIdentity(ITypeSymbol type, IReadOnlyDictionary<ISymbol, ITypeSymbol>? wrapperTypes, int remainingBindings = 8)
    {
        if (remainingBindings <= 0) return null;
        if (type is ITypeParameterSymbol)
            return wrapperTypes?.TryGetValue(type, out var boundType) == true
                ? GetLoadableTypeIdentity(boundType, wrapperTypes, remainingBindings - 1) : null;
        if (type is IArrayTypeSymbol array)
        {
            var elementType = GetLoadableTypeIdentity(array.ElementType, wrapperTypes, remainingBindings);
            return elementType is null ? null : elementType + "[" + new string(',', array.Rank - 1) + "]";
        }
        if (type is not INamedTypeSymbol namedType || namedType.IsUnboundGenericType) return null;
        var assemblyName = namedType.ContainingAssembly.Identity.Name;
        // Unity's runtime and reference facades use different names for the core library.
        if (assemblyName is "mscorlib" or "netstandard" or "System.Private.CoreLib" or "System.Runtime") assemblyName = "CoreLibrary";
        var name = assemblyName + "::" + GetMetadataTypeName(namedType.OriginalDefinition);
        var arguments = GetTypeArguments(namedType).Select(argument => GetLoadableTypeIdentity(argument, wrapperTypes, remainingBindings)).ToArray();
        if (arguments.Any(argument => argument is null)) return null;
        return arguments.Length == 0 ? name : name + "<" + string.Join(",", arguments) + ">";
    }

    private static IEnumerable<ITypeSymbol> GetTypeArguments(INamedTypeSymbol type) =>
        (type.ContainingType is null ? Enumerable.Empty<ITypeSymbol>() : GetTypeArguments(type.ContainingType)).Concat(type.TypeArguments);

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
