using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CodeGraphExtractor;

internal static partial class CodeAssetEdgeExtractor
{
    private static readonly JsonSerializerOptions ReferenceDataOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false
    };

    internal static CodeAssetEdgeDocument ExtractEdges(IReadOnlyList<CSharpCompilation> compilations,
        string unityProjectPath, string assetGraphPath, CodeGraph codeGraph, CancellationToken cancellationToken,
        IReadOnlyDictionary<CSharpCompilation, AssemblyResults>? storedResults = null)
    {
        var assetGraphBytes = File.ReadAllBytes(assetGraphPath);
        var referenceDataPath = UnityProjectPaths.GetCodeAssetReferencesPath(unityProjectPath);
        if (!File.Exists(referenceDataPath))
            throw new FileNotFoundException("Refresh Unity reference data with --unity-editor and --asset-graph first.", referenceDataPath);
        var referenceData = JsonSerializer.Deserialize<UnityCodeAssetReferenceData>(File.ReadAllBytes(referenceDataPath), ReferenceDataOptions)
            ?? throw new InvalidDataException("Unity code/asset reference data is empty.");
        var expectedAssetGraphHash = Convert.ToHexString(SHA256.HashData(assetGraphBytes)).ToLowerInvariant();
        if (referenceData.SchemaVersion != 2 || referenceData.AssetGraphSha256 != expectedAssetGraphHash
            || !UnityProjectPaths.ProjectPathComparer.Equals(Path.GetFullPath(referenceData.ProjectRoot), unityProjectPath))
            throw new InvalidDataException("Unity reference data belongs to a different project or asset scan. Refresh it with --unity-editor.");
        if (referenceData.AssetTypes.Any(asset => asset is null || asset.LoadableTypes is null || asset.LoadableTypes.Any(type => string.IsNullOrWhiteSpace(type)))
            || referenceData.ScriptReferences.Any(reference => reference is null)
            || referenceData.SerializedReferences.Any(reference => reference is null)
            || (referenceData.AddressableAssets ?? []).Any(asset => asset is null || asset.Keys is null || asset.Keys.Any(key => key is null)
                || asset.LoadableTypes is null || asset.LoadableTypes.Any(type => string.IsNullOrWhiteSpace(type)))
            || (referenceData.SerializedValues ?? []).Any(value => value is null)
            || referenceData.Diagnostics.Any(diagnostic => diagnostic is null))
            throw new InvalidDataException("Unity reference arrays must not contain null entries.");
        var codeNodeIds = codeGraph.Nodes.Select(codeNode => codeNode.Id).ToHashSet(StringComparer.Ordinal);
        string? GetProjectTypeNodeId(ISymbol symbol)
        {
            if (symbol is not INamedTypeSymbol namedType) return null;
            var nodeId = RoslynCodeGraphBuilder.CreateTypeId(namedType.OriginalDefinition);
            return codeNodeIds.Contains(nodeId) ? nodeId : null;
        }
        var collectedReferences = RoslynCodeAssetReferenceCollector.CollectAssetReferences(
            compilations, unityProjectPath, GetProjectTypeNodeId, cancellationToken, storedResults);
        var assets = ReadAssetIdentities(assetGraphBytes);
        return BuildEdgeDocument(assets, codeGraph, referenceData,
            collectedReferences.Fields, collectedReferences.References, cancellationToken);
    }

    internal static IReadOnlyList<AssetIdentity> ReadAssetIdentities(byte[] assetGraphBytes)
    {
        using var assetDocument = JsonDocument.Parse(System.Text.Encoding.UTF8.GetString(assetGraphBytes).TrimStart('\ufeff'));
        if (assetDocument.RootElement.ValueKind != JsonValueKind.Object || !assetDocument.RootElement.TryGetProperty("items", out var assetItems) || assetItems.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Expected the original asset-scan JSON with an items array.");
        var assetsByGuid = new Dictionary<string, AssetIdentity>(StringComparer.OrdinalIgnoreCase);
        foreach (var assetItem in assetItems.EnumerateArray())
        {
            if (assetItem.ValueKind != JsonValueKind.Object || !assetItem.TryGetProperty("_guid", out var guidProperty)
                || guidProperty.ValueKind != JsonValueKind.String || !assetItem.TryGetProperty("_path", out var pathProperty)
                || pathProperty.ValueKind != JsonValueKind.String)
                throw new InvalidDataException("Asset scan entries require _guid and _path strings.");
            var assetGuid = guidProperty.GetString();
            var assetPath = pathProperty.GetString();
            if (assetGuid is null || assetGuid.Length != 32 || !assetGuid.All(Uri.IsHexDigit)
                || assetPath is null || !(assetPath.StartsWith("Assets/", StringComparison.Ordinal)
                    || assetPath.StartsWith("Packages/", StringComparison.Ordinal))
                || assetPath.Contains('\\') || assetPath.Split('/').Any(part => part is "" or "." or ".."))
                throw new InvalidDataException("Asset scan entries require a Unity GUID and a project-relative file path.");
            if (!assetsByGuid.TryAdd(assetGuid, new AssetIdentity(assetGuid, assetPath)))
                throw new InvalidDataException($"Duplicate asset GUID '{assetGuid}'.");
        }
        return assetsByGuid.Values.ToArray();
    }

    internal static CodeAssetEdgeDocument BuildEdgeDocument(IReadOnlyList<AssetIdentity> assets, CodeGraph codeGraph,
        UnityCodeAssetReferenceData referenceData, IReadOnlyList<SerializedCodeField> codeFields,
        IReadOnlyList<CodeAssetLoadReference> loadReferences, CancellationToken cancellationToken = default)
    {
        var linkState = new EdgeLinkState(assets, codeGraph, referenceData, codeFields);
        foreach (var scriptReference in referenceData.ScriptReferences)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AddScriptEdge(scriptReference, linkState);
        }
        foreach (var serializedReference in referenceData.SerializedReferences)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AddSerializedFieldEdge(serializedReference, linkState);
        }
        foreach (var loadReference in loadReferences)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AddAssetLoadEdge(loadReference, linkState);
        }
        return CreateOrderedDocument(linkState.Edges, linkState.Diagnostics);
    }

    private static void AddScriptEdge(UnityScriptReference scriptReference, EdgeLinkState linkState)
    {
        var ownerAsset = GetOwnerAsset(scriptReference.OwnerGuid, linkState);
        if (!linkState.CodeNodesById.TryGetValue(scriptReference.CodeNodeId, out var codeNode))
        {
            linkState.Diagnostics.Add(new CodeAssetDiagnostic("MissingScriptType", "The script type is outside the code graph.",
                ownerAsset.Guid, scriptReference.CodeNodeId, scriptReference.ScriptPath));
            return;
        }
        if (!codeNode.Declarations.Any(declaration => declaration.FilePath == scriptReference.ScriptPath))
        {
            linkState.Diagnostics.Add(new CodeAssetDiagnostic("ScriptDeclarationMismatch", "The script path does not declare the supplied code type.",
                ownerAsset.Guid, codeNode.Id, scriptReference.ScriptPath));
            return;
        }
        linkState.Edges.Add(new CodeAssetEdge(ownerAsset.Guid, codeNode.Id, CodeAssetRelationships.UsesScript, scriptReference.ScriptPath,
            [new CodeAssetReferenceSite("Script", ownerAsset.Guid, scriptReference.ObjectPath)]));
    }

    private static void AddSerializedFieldEdge(UnitySerializedReference serializedReference, EdgeLinkState linkState)
    {
        var ownerAsset = GetOwnerAsset(serializedReference.OwnerGuid, linkState);
        if (!linkState.CodeFieldsByTypeAndName.TryGetValue((serializedReference.CodeNodeId, serializedReference.FieldName), out var codeField))
        {
            linkState.Diagnostics.Add(new CodeAssetDiagnostic("MissingSerializedField", "The declaring serialized field is outside the code graph.",
                ownerAsset.Guid, serializedReference.CodeNodeId, PropertyPath: serializedReference.PropertyPath));
            return;
        }
        if (!linkState.AssetsByGuid.TryGetValue(serializedReference.TargetGuid, out var targetAsset))
        {
            linkState.Diagnostics.Add(new CodeAssetDiagnostic("MissingAsset", "The configured target is outside the asset graph.",
                serializedReference.TargetGuid, codeField.CodeNodeId, codeField.Location.FilePath, serializedReference.PropertyPath));
            return;
        }
        linkState.Edges.Add(new CodeAssetEdge(codeField.CodeNodeId, targetAsset.Guid, CodeAssetRelationships.ReferencesAsset, codeField.Location.FilePath,
            [new CodeAssetReferenceSite(serializedReference.Kind, ownerAsset.Guid, serializedReference.ObjectPath, serializedReference.PropertyPath,
                codeField.FieldName, codeField.Location.Line, codeField.Location.Column)]));
    }

    private static void AddAssetLoadEdge(CodeAssetLoadReference loadReference, EdgeLinkState linkState)
    {
        if (!linkState.CodeNodesById.ContainsKey(loadReference.CodeNodeId))
            throw new InvalidDataException("An asset load refers to an absent code node.");
        if (TryAddSceneOrBundleEdges(loadReference, linkState)) return;
        if (loadReference.KeySet is { } keySet)
        {
            AddAddressableKeySetEdges(loadReference, keySet, linkState);
            return;
        }
        if (loadReference.LookupKey is null && loadReference.FieldLookup is null && loadReference.KeyPattern is not null)
        {
            AddPotentialAssetLoadEdges(loadReference, linkState);
            return;
        }
        if (loadReference.FieldLookup is not { } fieldLookup)
        {
            AddResolvedAssetLoadEdges(loadReference, null, linkState);
            return;
        }
        var configuredValues = linkState.SerializedValues.GetValueOrDefault((fieldLookup.CodeNodeId, fieldLookup.PropertyPath)) ?? [];
        if (configuredValues.Length == 0)
        {
            AddLoadDiagnostic("DynamicAssetPath", $"No saved value is available for '{fieldLookup.PropertyPath}'. The target is not determined by the saved project data.", loadReference, linkState);
            return;
        }
        foreach (var configuredValue in configuredValues)
            AddResolvedAssetLoadEdges(loadReference with { LookupKey = configuredValue.Value, FieldLookup = null }, configuredValue, linkState);
    }

    // The most targets that one statically constrained key can give potential edges to.
    internal const int MaxPotentialTargets = 100;

    private static void AddPotentialAssetLoadEdges(CodeAssetLoadReference loadReference, EdgeLinkState linkState)
    {
        if (loadReference.HasDynamicTypeFilter)
        {
            AddLoadDiagnostic("DynamicTypeFilter", "The asset type filter is not statically known.", loadReference, linkState);
            loadReference = loadReference with { RequestedType = null, HasDynamicTypeFilter = false, IsPotential = true };
        }
        var isAddressable = loadReference.Api.StartsWith("Addressables.", StringComparison.Ordinal) || loadReference.Api.StartsWith("AssetReference.", StringComparison.Ordinal);
        var isEditorLoad = loadReference.Api == CodeAssetLoadApis.AssetDatabaseLoadAssetAtPath;
        var pattern = loadReference.KeyPattern!;
        if (loadReference.Api == CodeAssetLoadApis.ResourcesLoadAll) pattern = pattern[..^1] + "(?:/.*)?$";
        var options = System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.Singleline
            | System.Text.RegularExpressions.RegexOptions.NonBacktracking;
        if (!isAddressable) options |= System.Text.RegularExpressions.RegexOptions.IgnoreCase;
        System.Text.RegularExpressions.Regex matcher;
        try { matcher = new System.Text.RegularExpressions.Regex(pattern, options); }
        catch (NotSupportedException)
        {
            AddLoadDiagnostic("ComplexAssetKey", "The key expression exceeds the static pattern matching limit.", loadReference, linkState);
            return;
        }
        IEnumerable<string> availableKeys = isAddressable ? linkState.AddressableAssetsByKey.Keys
            : isEditorLoad ? linkState.AssetsByPath.Keys : linkState.AssetsByResourceKey.Keys;
        var previousEdgeCount = linkState.Edges.Count;
        var previousDiagnosticCount = linkState.Diagnostics.Count;
        foreach (var key in availableKeys.Where(key => matcher.IsMatch(key)).Order(StringComparer.Ordinal))
            AddResolvedAssetLoadEdges(loadReference with { LookupKey = key, KeyPattern = null, IsPotential = true }, null, linkState);
        var candidateCount = linkState.Edges.Skip(previousEdgeCount).Select(edge => edge.TargetNodeId).Distinct().Count();
        // A key such as "Assets/" + name matches almost every asset. Those edges say nothing and flood the graph.
        if (candidateCount > MaxPotentialTargets)
        {
            linkState.Edges.RemoveRange(previousEdgeCount, linkState.Edges.Count - previousEdgeCount);
            linkState.Diagnostics.RemoveRange(previousDiagnosticCount, linkState.Diagnostics.Count - previousDiagnosticCount);
            AddLoadDiagnostic("BroadAssetKey", $"The key expression can match {candidateCount} assets. Potential edges are added only for "
                + $"{MaxPotentialTargets} or fewer targets.", loadReference, linkState);
            return;
        }
        AddLoadDiagnostic(candidateCount == 0 ? "UnresolvedAssetLoad" : "PotentialAssetLoad", candidateCount == 0
            ? "The statically constrained key matches no known asset."
            : $"Static analysis found {candidateCount} possible asset targets; the selected key depends on execution.", loadReference, linkState);
    }

    private static void AddAddressableKeySetEdges(CodeAssetLoadReference loadReference, CodeAssetLoadKeySet keySet, EdgeLinkState linkState)
    {
        if (keySet.MergeMode is not (0 or 1 or 2))
        {
            AddLoadDiagnostic("DynamicMergeMode", "The Addressables merge mode is not statically known.", loadReference, linkState);
            return;
        }
        if (loadReference.HasDynamicTypeFilter)
        {
            AddLoadDiagnostic("DynamicTypeFilter", "The Addressables load uses an unknown type filter.", loadReference, linkState);
            loadReference = loadReference with { RequestedType = null, HasDynamicTypeFilter = false, IsPotential = true };
        }
        var configuredFields = keySet.Keys?.Select(key => key.FieldLookup).OfType<CodeAssetFieldLookup>().ToArray() ?? [];
        var configuredValues = keySet.CollectionField is { } collectionField
            ? linkState.SerializedValues.Where(pair => pair.Key.CodeNodeId == collectionField.CodeNodeId
                && TryReadCollectionIndex(pair.Key.PropertyPath, collectionField.PropertyPath, out _)).SelectMany(pair => pair.Value).ToArray()
            : configuredFields.SelectMany(field => linkState.SerializedValues.GetValueOrDefault((field.CodeNodeId, field.PropertyPath)) ?? []).ToArray();
        UnitySerializedValue?[] contexts = configuredValues.GroupBy(value => (value.OwnerGuid, value.ObjectPath)).Select(group => group.First()).ToArray();
        var valuesByContext = configuredValues.ToLookup(value => (value.OwnerGuid, value.ObjectPath));
        if (keySet.CollectionField is null && configuredFields.Length == 0) contexts = [null];
        if (contexts.Length == 0)
            AddLoadDiagnostic("DynamicAssetPath", "No saved values are available for the Addressables key collection.", loadReference, linkState);
        foreach (var context in contexts)
        {
            var ownerValues = context is null ? [] : valuesByContext[(context.OwnerGuid, context.ObjectPath)].ToArray();
            var keys = ResolveConfiguredKeySet(keySet, ownerValues);
            if (keys is null)
            {
                AddLoadDiagnostic("DynamicAssetPath", "An Addressables key collection contains an unresolved value.", loadReference, linkState);
                continue;
            }
            var mergedLocations = MergeAddressableLocations(keys, keySet.MergeMode.Value, loadReference, linkState);
            var candidates = mergedLocations.Where(entry => linkState.AssetsByGuid.ContainsKey(entry.AssetGuid))
                .Select(entry => linkState.AssetsByGuid[entry.AssetGuid]).Distinct().ToArray();
            var modeName = keySet.MergeMode.Value switch { 0 => "UseFirst", 1 => "Union", _ => "Intersection" };
            AddCandidateAssetEdges(loadReference with { LookupKey = modeName + JsonSerializer.Serialize(keys) }, context,
                candidates, isEditorLoad: false, isFolderLoad: false, isAddressableLoad: true, linkState);
        }
    }

    private static string[]? ResolveConfiguredKeySet(CodeAssetLoadKeySet keySet, UnitySerializedValue[] ownerValues)
    {
        if (ownerValues.Any(value => value.Kind == "NullKey")) return null;
        if (keySet.CollectionField is { } field)
        {
            var orderedValues = ownerValues.OrderBy(value => TryReadCollectionIndex(value.PropertyPath, field.PropertyPath, out var index) ? index : int.MaxValue).ToArray();
            if (orderedValues.Where((value, index) => !TryReadCollectionIndex(value.PropertyPath, field.PropertyPath, out var actualIndex) || actualIndex != index).Any()) return null;
            return orderedValues.Select(value => value.Value).ToArray();
        }
        if (keySet.Keys is null) return null;
        var resolvedKeys = new List<string>();
        foreach (var key in keySet.Keys)
        {
            if (key.LookupKey is { } literal) { resolvedKeys.Add(literal); continue; }
            if (key.FieldLookup is not { } fieldLookup) return null;
            var matches = ownerValues.Where(value => value.CodeNodeId == fieldLookup.CodeNodeId
                && value.PropertyPath == fieldLookup.PropertyPath).Select(value => value.Value).Distinct(StringComparer.Ordinal).ToArray();
            if (matches.Length != 1) return null;
            resolvedKeys.Add(matches[0]);
        }
        return resolvedKeys.ToArray();
    }

    private static bool TryReadCollectionIndex(string propertyPath, string collectionPath, out int index)
    {
        index = 0;
        var prefix = collectionPath + ".Array.data[";
        return propertyPath.StartsWith(prefix, StringComparison.Ordinal) && propertyPath.EndsWith(']')
            && int.TryParse(propertyPath.AsSpan(prefix.Length, propertyPath.Length - prefix.Length - 1), out index) && index >= 0;
    }

    private static IReadOnlyCollection<UnityAddressableAsset> MergeAddressableLocations(string[] keys, int mergeMode,
        CodeAssetLoadReference loadReference, EdgeLinkState linkState)
    {
        // Merge catalog locations before projecting to files: two different sprites in one file do not intersect.
        HashSet<UnityAddressableAsset>? locations = null;
        foreach (var key in keys)
        {
            var matches = GetAddressableEntries(key, loadReference, linkState);
            if (mergeMode == 0)
            {
                if (matches.Length > 0) return matches;
                continue;
            }
            if (locations is null) locations = new HashSet<UnityAddressableAsset>(matches, ReferenceEqualityComparer.Instance);
            else if (mergeMode == 1) locations.UnionWith(matches);
            else locations.IntersectWith(matches);
        }
        return locations is null ? [] : locations;
    }

    private static void AddResolvedAssetLoadEdges(CodeAssetLoadReference loadReference, UnitySerializedValue? configuredValue, EdgeLinkState linkState)
    {
        var isEditorLoad = loadReference.Api == CodeAssetLoadApis.AssetDatabaseLoadAssetAtPath;
        var isFolderLoad = loadReference.Api == CodeAssetLoadApis.ResourcesLoadAll;
        var isAddressableLoad = loadReference.Api.StartsWith("Addressables.", StringComparison.Ordinal)
            || loadReference.Api.StartsWith("AssetReference.", StringComparison.Ordinal);
        if (!isEditorLoad && !isFolderLoad
            && !isAddressableLoad && loadReference.Api is not (CodeAssetLoadApis.ResourcesLoad or CodeAssetLoadApis.ResourcesLoadAsync))
            throw new InvalidDataException($"Unknown asset load API '{loadReference.Api}'.");
        if (loadReference.LookupKey is null)
        {
            AddLoadDiagnostic("DynamicAssetPath", $"{loadReference.Api} uses a non-constant path.", loadReference, linkState);
            return;
        }
        if (loadReference.HasDynamicTypeFilter)
        {
            AddLoadDiagnostic("DynamicTypeFilter", $"{loadReference.Api}('{loadReference.LookupKey}') uses a generic or non-constant type filter.",
                loadReference, linkState);
            loadReference = loadReference with { RequestedType = null, HasDynamicTypeFilter = false, IsPotential = true };
        }
        // Resources.LoadAll("Folder/") and LoadAll("") are valid: they load a folder and every Resources asset.
        var lookupKey = isFolderLoad ? loadReference.LookupKey.TrimEnd('/') : loadReference.LookupKey;
        if (!isAddressableLoad && !(isFolderLoad && lookupKey.Length == 0) && !IsValidLookupKey(lookupKey, isEditorLoad))
        {
            AddLoadDiagnostic("InvalidAssetPath", $"{loadReference.Api}('{loadReference.LookupKey}') is not a valid lookup path.", loadReference, linkState);
            return;
        }
        var candidateAssets = isAddressableLoad ? GetAddressableAssets(lookupKey, loadReference, linkState)
            : isEditorLoad ? linkState.AssetsByPath.GetValueOrDefault(lookupKey) ?? []
            : isFolderLoad ? GetResourceFolderAssets(lookupKey, linkState)
            : linkState.AssetsByResourceKey.GetValueOrDefault(lookupKey) ?? [];
        AddCandidateAssetEdges(loadReference, configuredValue, candidateAssets, isEditorLoad, isFolderLoad, isAddressableLoad, linkState);
    }

    private static void AddCandidateAssetEdges(CodeAssetLoadReference loadReference, UnitySerializedValue? configuredValue,
        AssetIdentity[] candidateAssets, bool isEditorLoad, bool isFolderLoad, bool isAddressableLoad, EdgeLinkState linkState)
    {
        if (loadReference.Api.EndsWith("LoadSceneAsync", StringComparison.Ordinal))
            candidateAssets = candidateAssets.Where(asset => asset.Path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)).ToArray();
        else if (isAddressableLoad)
            candidateAssets = candidateAssets.Where(asset => !asset.Path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (loadReference.RequestedType is not null && !isAddressableLoad)
            candidateAssets = candidateAssets.Where(asset => linkState.LoadableTypesByGuid.GetValueOrDefault(asset.Guid, [])
                .Contains(loadReference.RequestedType, StringComparer.Ordinal)).ToArray();
        if (candidateAssets.Length == 0)
        {
            if (loadReference.IsPotential) return;
            AddLoadDiagnostic("UnresolvedAssetLoad", $"{loadReference.Api}('{loadReference.LookupKey}') matches no asset of the requested type.",
                loadReference, linkState);
            return;
        }
        // Preserve every possible file when a single-asset lookup has several matches.
        if (candidateAssets.Length > 1 && !loadReference.IsPotential && !isFolderLoad && loadReference.Api != CodeAssetLoadApis.AddressablesLoadAssetsAsync)
        {
            AddLoadDiagnostic("AmbiguousAssetLoad", $"{loadReference.Api}('{loadReference.LookupKey}') matches {candidateAssets.Length} assets.",
                loadReference, linkState);
            loadReference = loadReference with { IsPotential = true };
        }
        foreach (var targetAsset in candidateAssets)
            linkState.Edges.Add(new CodeAssetEdge(loadReference.CodeNodeId, targetAsset.Guid, CodeAssetRelationships.LoadsAsset,
                loadReference.Location.FilePath, [new CodeAssetReferenceSite(loadReference.Api, configuredValue?.OwnerGuid,
                    configuredValue?.ObjectPath, configuredValue?.PropertyPath, Member: loadReference.Member,
                    Line: loadReference.Location.Line, Column: loadReference.Location.Column, LookupKey: loadReference.LookupKey, EditorOnly: isEditorLoad,
                    IsPotential: loadReference.IsPotential ? true : null)]));
    }

    private static AssetIdentity[] GetAddressableAssets(string key, CodeAssetLoadReference loadReference, EdgeLinkState linkState)
    {
        return GetAddressableEntries(key, loadReference, linkState).Where(entry => linkState.AssetsByGuid.ContainsKey(entry.AssetGuid))
            .Select(entry => linkState.AssetsByGuid[entry.AssetGuid]).Distinct().ToArray();
    }

    private static UnityAddressableAsset[] GetAddressableEntries(string key, CodeAssetLoadReference loadReference, EdgeLinkState linkState)
    {
        var matchingEntries = (linkState.AddressableAssetsByKey.GetValueOrDefault(key) ?? [])
            .Where(entry => (loadReference.RequestedType is null || entry.LoadableTypes.Contains(loadReference.RequestedType, StringComparer.Ordinal))
                && (!linkState.AssetsByGuid.TryGetValue(entry.AssetGuid, out var asset) || !asset.Path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)
                    || loadReference.Api.EndsWith("LoadSceneAsync", StringComparison.Ordinal))).ToArray();
        var matchingGuids = matchingEntries.Select(entry => entry.AssetGuid).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (var guid in matchingGuids.Where(guid => !linkState.AssetsByGuid.ContainsKey(guid)))
            linkState.Diagnostics.Add(new CodeAssetDiagnostic("MissingAsset", "The Addressable target is outside the asset graph.",
                guid, loadReference.CodeNodeId, loadReference.Location.FilePath, Line: loadReference.Location.Line));
        return matchingEntries;
    }

    // Unity's LoadAll includes subfolders, and a key naming a file returns that file.
    private static AssetIdentity[] GetResourceFolderAssets(string folderKey, EdgeLinkState linkState) => linkState.AssetsByResourceKey
        .Where(entry => folderKey.Length == 0 || entry.Key.Equals(folderKey, StringComparison.OrdinalIgnoreCase)
            || entry.Key.StartsWith(folderKey + "/", StringComparison.OrdinalIgnoreCase))
        .SelectMany(entry => entry.Value).Distinct().ToArray();

    private static AssetIdentity GetOwnerAsset(string ownerGuid, EdgeLinkState linkState) =>
        linkState.AssetsByGuid.TryGetValue(ownerGuid, out var ownerAsset) ? ownerAsset
            : throw new InvalidDataException($"Reference owner '{ownerGuid}' is absent from the asset graph.");

    private static void AddLoadDiagnostic(string diagnosticCode, string message, CodeAssetLoadReference loadReference, EdgeLinkState linkState) =>
        linkState.Diagnostics.Add(new CodeAssetDiagnostic(diagnosticCode, message,
            CodeNodeId: loadReference.CodeNodeId, CodeFilePath: loadReference.Location.FilePath, Line: loadReference.Location.Line));

    private static bool IsValidLookupKey(string lookupKey, bool isEditorLoad) =>
        !string.IsNullOrWhiteSpace(lookupKey) && !lookupKey.Contains('\\') && !lookupKey.Contains(':')
        && !lookupKey.Split('/').Any(part => part is "" or "." or "..")
        && (!isEditorLoad || lookupKey.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)
            || lookupKey.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase));

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

    private static string? GetResourceLookupKey(string assetPath)
    {
        if (assetPath.Split('/').Contains("Editor", StringComparer.Ordinal)
            || Path.GetExtension(assetPath).ToLowerInvariant() is ".cs" or ".dll" or ".asmdef" or ".asmref" or ".rsp") return null;
        const string resourcesMarker = "/Resources/";
        var resourcesOffset = assetPath.IndexOf(resourcesMarker, StringComparison.Ordinal);
        if (resourcesOffset < 0 || assetPath.IndexOf(resourcesMarker, resourcesOffset + resourcesMarker.Length, StringComparison.Ordinal) >= 0) return null;
        var resourceKey = assetPath[(resourcesOffset + resourcesMarker.Length)..];
        var extension = Path.GetExtension(resourceKey);
        return extension.Length == 0 ? resourceKey : resourceKey[..^extension.Length];
    }

    internal static CodeAssetEdgeDocument CreateOrderedDocument(IEnumerable<CodeAssetEdge> collectedEdges, IEnumerable<CodeAssetDiagnostic> collectedDiagnostics)
    {
        var edges = collectedEdges.GroupBy(edge => (edge.SourceNodeId, edge.TargetNodeId, edge.Relationship, edge.CodeFilePath))
            .Select(group => new CodeAssetEdge(group.Key.SourceNodeId, group.Key.TargetNodeId, group.Key.Relationship, group.Key.CodeFilePath,
                group.SelectMany(edge => edge.Sites).Distinct().OrderBy(site => site.OwnerAssetGuid, StringComparer.Ordinal)
                    .ThenBy(site => site.ObjectPath, StringComparer.Ordinal).ThenBy(site => site.PropertyPath, StringComparer.Ordinal)
                    .ThenBy(site => site.Member, StringComparer.Ordinal).ThenBy(site => site.Line).ThenBy(site => site.Column).ToArray()))
            .OrderBy(edge => edge.SourceNodeId, StringComparer.Ordinal).ThenBy(edge => edge.TargetNodeId, StringComparer.Ordinal)
            .ThenBy(edge => edge.Relationship, StringComparer.Ordinal).ThenBy(edge => edge.CodeFilePath, StringComparer.Ordinal).ToArray();
        var diagnostics = collectedDiagnostics.Distinct().OrderBy(diagnostic => diagnostic.Code, StringComparer.Ordinal)
            .ThenBy(diagnostic => diagnostic.AssetGuid, StringComparer.Ordinal).ThenBy(diagnostic => diagnostic.CodeNodeId, StringComparer.Ordinal)
            .ThenBy(diagnostic => diagnostic.CodeFilePath, StringComparer.Ordinal).ThenBy(diagnostic => diagnostic.Line)
            .ThenBy(diagnostic => diagnostic.PropertyPath, StringComparer.Ordinal).ThenBy(diagnostic => diagnostic.Message, StringComparer.Ordinal).ToArray();
        return new CodeAssetEdgeDocument(1, edges, diagnostics);
    }

    private sealed class EdgeLinkState
    {
        internal readonly Dictionary<string, AssetIdentity> AssetsByGuid;
        internal readonly Dictionary<string, CodeNode> CodeNodesById;
        internal readonly Dictionary<(string Type, string Name), SerializedCodeField> CodeFieldsByTypeAndName;
        internal readonly Dictionary<string, IReadOnlyList<string>> LoadableTypesByGuid;
        internal readonly Dictionary<string, AssetIdentity[]> AssetsByPath;
        internal readonly Dictionary<string, AssetIdentity[]> AssetsByResourceKey;
        internal readonly Dictionary<string, UnityAddressableAsset[]> AddressableAssetsByKey;
        internal readonly Dictionary<(string CodeNodeId, string PropertyPath), UnitySerializedValue[]> SerializedValues;
        internal readonly IReadOnlyList<UnityBuildScene> BuildScenes;
        internal readonly IReadOnlyList<UnityAssetBundle> AssetBundles;
        internal readonly List<CodeAssetEdge> Edges = [];
        internal readonly List<CodeAssetDiagnostic> Diagnostics;

        internal EdgeLinkState(IReadOnlyList<AssetIdentity> assets, CodeGraph codeGraph,
            UnityCodeAssetReferenceData referenceData, IReadOnlyList<SerializedCodeField> codeFields)
        {
            AssetsByGuid = assets.ToDictionary(asset => asset.Guid, StringComparer.OrdinalIgnoreCase);
            CodeNodesById = codeGraph.Nodes.ToDictionary(codeNode => codeNode.Id, StringComparer.Ordinal);
            CodeFieldsByTypeAndName = codeFields.ToDictionary(field => (field.CodeNodeId, field.FieldName));
            LoadableTypesByGuid = referenceData.AssetTypes.ToDictionary(asset => asset.AssetGuid, asset => asset.LoadableTypes, StringComparer.OrdinalIgnoreCase);
            BuildScenes = referenceData.BuildScenes ?? [];
            AssetBundles = referenceData.AssetBundles ?? [];
            AssetsByPath = assets.GroupBy(asset => asset.Path, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.OrdinalIgnoreCase);
            AssetsByResourceKey = assets.Select(asset => (Asset: asset, ResourceKey: GetResourceLookupKey(asset.Path)))
                .Where(entry => entry.ResourceKey is not null).GroupBy(entry => entry.ResourceKey!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Select(entry => entry.Asset).ToArray(), StringComparer.OrdinalIgnoreCase);
            AddressableAssetsByKey = (referenceData.AddressableAssets ?? []).SelectMany(asset => asset.Keys.Select(key => (Key: key, Asset: asset)))
                .GroupBy(entry => entry.Key, StringComparer.Ordinal).ToDictionary(group => group.Key,
                    group => group.Select(entry => entry.Asset).ToArray(), StringComparer.Ordinal);
            SerializedValues = (referenceData.SerializedValues ?? []).GroupBy(value => (value.CodeNodeId, value.PropertyPath))
                .ToDictionary(group => group.Key, group => group.ToArray());
            // Unity's JsonUtility writes absent strings as "", while this document omits absent values.
            Diagnostics = referenceData.Diagnostics.Select(diagnostic => diagnostic with
            {
                AssetGuid = NullIfEmpty(diagnostic.AssetGuid), CodeNodeId = NullIfEmpty(diagnostic.CodeNodeId),
                CodeFilePath = NullIfEmpty(diagnostic.CodeFilePath), PropertyPath = NullIfEmpty(diagnostic.PropertyPath)
            }).ToList();
        }
    }
}
