using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CodeGraphExtractor;

internal static class CodeAssetEdgeExtractor
{
    private static readonly JsonSerializerOptions ReferenceDataOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false
    };

    internal static CodeAssetEdgeDocument ExtractEdges(IReadOnlyList<CSharpCompilation> compilations,
        string unityProjectPath, string assetGraphPath, CodeGraph codeGraph, CancellationToken cancellationToken)
    {
        var assetGraphBytes = File.ReadAllBytes(assetGraphPath);
        var referenceDataPath = UnityProjectPaths.GetCodeAssetReferencesPath(unityProjectPath);
        if (!File.Exists(referenceDataPath))
            throw new FileNotFoundException("Refresh Unity reference data with --unity-editor and --asset-graph first.", referenceDataPath);
        var referenceData = JsonSerializer.Deserialize<UnityCodeAssetReferenceData>(File.ReadAllBytes(referenceDataPath), ReferenceDataOptions)
            ?? throw new InvalidDataException("Unity code/asset reference data is empty.");
        var expectedAssetGraphHash = Convert.ToHexString(SHA256.HashData(assetGraphBytes)).ToLowerInvariant();
        if (referenceData.SchemaVersion != 1 || referenceData.AssetGraphSha256 != expectedAssetGraphHash
            || !UnityProjectPaths.ProjectPathComparer.Equals(Path.GetFullPath(referenceData.ProjectRoot), unityProjectPath))
            throw new InvalidDataException("Unity reference data belongs to a different project or asset scan. Refresh it with --unity-editor.");
        if (referenceData.AssetTypes.Any(asset => asset is null || asset.LoadableTypes is null || asset.LoadableTypes.Any(type => string.IsNullOrWhiteSpace(type)))
            || referenceData.ScriptReferences.Any(reference => reference is null)
            || referenceData.SerializedReferences.Any(reference => reference is null)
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
            compilations, unityProjectPath, GetProjectTypeNodeId, cancellationToken);
        return BuildEdgeDocument(ReadAssetIdentities(assetGraphBytes), codeGraph, referenceData,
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
        return CreateOrderedDocument(linkState);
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
            [new CodeAssetReferenceSite("SerializedField", ownerAsset.Guid, serializedReference.ObjectPath, serializedReference.PropertyPath,
                codeField.FieldName, codeField.Location.Line, codeField.Location.Column)]));
    }

    private static void AddAssetLoadEdge(CodeAssetLoadReference loadReference, EdgeLinkState linkState)
    {
        if (!linkState.CodeNodesById.ContainsKey(loadReference.CodeNodeId))
            throw new InvalidDataException("An asset load refers to an absent code node.");
        var isEditorLoad = loadReference.Api == CodeAssetLoadApis.AssetDatabaseLoadAssetAtPath;
        var isFolderLoad = loadReference.Api == CodeAssetLoadApis.ResourcesLoadAll;
        if (!isEditorLoad && !isFolderLoad
            && loadReference.Api is not (CodeAssetLoadApis.ResourcesLoad or CodeAssetLoadApis.ResourcesLoadAsync))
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
            return;
        }
        // Resources.LoadAll("Folder/") and LoadAll("") are valid: they load a folder and every Resources asset.
        var lookupKey = isFolderLoad ? loadReference.LookupKey.TrimEnd('/') : loadReference.LookupKey;
        if (!(isFolderLoad && lookupKey.Length == 0) && !IsValidLookupKey(lookupKey, isEditorLoad))
        {
            AddLoadDiagnostic("InvalidAssetPath", $"{loadReference.Api}('{loadReference.LookupKey}') is not a valid lookup path.", loadReference, linkState);
            return;
        }
        var candidateAssets = isEditorLoad ? linkState.AssetsByPath.GetValueOrDefault(lookupKey) ?? []
            : isFolderLoad ? GetResourceFolderAssets(lookupKey, linkState)
            : linkState.AssetsByResourceKey.GetValueOrDefault(lookupKey) ?? [];
        if (loadReference.RequestedType is not null)
            candidateAssets = candidateAssets.Where(asset => linkState.LoadableTypesByGuid.GetValueOrDefault(asset.Guid, [])
                .Contains(loadReference.RequestedType, StringComparer.Ordinal)).ToArray();
        if (candidateAssets.Length == 0)
        {
            AddLoadDiagnostic("UnresolvedAssetLoad", $"{loadReference.Api}('{loadReference.LookupKey}') matches no asset of the requested type.",
                loadReference, linkState);
            return;
        }
        // Unity returns one arbitrary match for Load/LoadAsync, so several matches are reported instead of guessed.
        if (candidateAssets.Length > 1 && !isFolderLoad)
        {
            AddLoadDiagnostic("AmbiguousAssetLoad", $"{loadReference.Api}('{loadReference.LookupKey}') matches {candidateAssets.Length} assets.",
                loadReference, linkState);
            return;
        }
        foreach (var targetAsset in candidateAssets)
            linkState.Edges.Add(new CodeAssetEdge(loadReference.CodeNodeId, targetAsset.Guid, CodeAssetRelationships.LoadsAsset,
                loadReference.Location.FilePath, [new CodeAssetReferenceSite(loadReference.Api, Member: loadReference.Member,
                    Line: loadReference.Location.Line, Column: loadReference.Location.Column, LookupKey: loadReference.LookupKey, EditorOnly: isEditorLoad)]));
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

    private static CodeAssetEdgeDocument CreateOrderedDocument(EdgeLinkState linkState)
    {
        var edges = linkState.Edges.GroupBy(edge => (edge.SourceNodeId, edge.TargetNodeId, edge.Relationship, edge.CodeFilePath))
            .Select(group => new CodeAssetEdge(group.Key.SourceNodeId, group.Key.TargetNodeId, group.Key.Relationship, group.Key.CodeFilePath,
                group.SelectMany(edge => edge.Sites).Distinct().OrderBy(site => site.OwnerAssetGuid, StringComparer.Ordinal)
                    .ThenBy(site => site.ObjectPath, StringComparer.Ordinal).ThenBy(site => site.PropertyPath, StringComparer.Ordinal)
                    .ThenBy(site => site.Member, StringComparer.Ordinal).ThenBy(site => site.Line).ThenBy(site => site.Column).ToArray()))
            .OrderBy(edge => edge.SourceNodeId, StringComparer.Ordinal).ThenBy(edge => edge.TargetNodeId, StringComparer.Ordinal)
            .ThenBy(edge => edge.Relationship, StringComparer.Ordinal).ThenBy(edge => edge.CodeFilePath, StringComparer.Ordinal).ToArray();
        var diagnostics = linkState.Diagnostics.Distinct().OrderBy(diagnostic => diagnostic.Code, StringComparer.Ordinal)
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
        internal readonly List<CodeAssetEdge> Edges = [];
        internal readonly List<CodeAssetDiagnostic> Diagnostics;

        internal EdgeLinkState(IReadOnlyList<AssetIdentity> assets, CodeGraph codeGraph,
            UnityCodeAssetReferenceData referenceData, IReadOnlyList<SerializedCodeField> codeFields)
        {
            AssetsByGuid = assets.ToDictionary(asset => asset.Guid, StringComparer.OrdinalIgnoreCase);
            CodeNodesById = codeGraph.Nodes.ToDictionary(codeNode => codeNode.Id, StringComparer.Ordinal);
            CodeFieldsByTypeAndName = codeFields.ToDictionary(field => (field.CodeNodeId, field.FieldName));
            LoadableTypesByGuid = referenceData.AssetTypes.ToDictionary(asset => asset.AssetGuid, asset => asset.LoadableTypes, StringComparer.OrdinalIgnoreCase);
            AssetsByPath = assets.GroupBy(asset => asset.Path, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.OrdinalIgnoreCase);
            AssetsByResourceKey = assets.Select(asset => (Asset: asset, ResourceKey: GetResourceLookupKey(asset.Path)))
                .Where(entry => entry.ResourceKey is not null).GroupBy(entry => entry.ResourceKey!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Select(entry => entry.Asset).ToArray(), StringComparer.OrdinalIgnoreCase);
            // Unity's JsonUtility writes absent strings as "", while this document omits absent values.
            Diagnostics = referenceData.Diagnostics.Select(diagnostic => diagnostic with
            {
                AssetGuid = NullIfEmpty(diagnostic.AssetGuid), CodeNodeId = NullIfEmpty(diagnostic.CodeNodeId),
                CodeFilePath = NullIfEmpty(diagnostic.CodeFilePath), PropertyPath = NullIfEmpty(diagnostic.PropertyPath)
            }).ToList();
        }
    }
}
