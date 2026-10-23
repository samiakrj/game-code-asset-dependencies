namespace CodeGraphExtractor;

/// <summary>Cross-graph edges only; endpoint IDs belong to the existing code and asset graphs.</summary>
public sealed record CodeAssetEdgeDocument(
    int SchemaVersion, IReadOnlyList<CodeAssetEdge> Edges, IReadOnlyList<CodeAssetDiagnostic> Diagnostics);

public sealed record CodeAssetEdge(
    string SourceNodeId, string TargetNodeId, string Relationship, string CodeFilePath,
    IReadOnlyList<CodeAssetReferenceSite> Sites);

public sealed record CodeAssetReferenceSite(
    string Kind, string? OwnerAssetGuid = null, string? ObjectPath = null, string? PropertyPath = null,
    string? Member = null, int? Line = null, int? Column = null, string? LookupKey = null, bool EditorOnly = false,
    bool? IsPotential = null);

public sealed record CodeAssetDiagnostic(
    string Code, string Message, string? AssetGuid = null, string? CodeNodeId = null,
    string? CodeFilePath = null, string? PropertyPath = null, int? Line = null);

public static class CodeAssetRelationships
{
    public const string UsesScript = "UsesScript";
    public const string ReferencesAsset = "ReferencesAsset";
    public const string LoadsAsset = "LoadsAsset";
}

/// <summary>Site kinds naming the recognized Unity asset-loading APIs.</summary>
internal static class CodeAssetLoadApis
{
    internal const string ResourcesLoad = "Resources.Load";
    internal const string ResourcesLoadAsync = "Resources.LoadAsync";
    internal const string ResourcesLoadAll = "Resources.LoadAll";
    internal const string AssetDatabaseLoadAssetAtPath = "AssetDatabase.LoadAssetAtPath";
    internal const string AddressablesLoadAssetsAsync = "Addressables.LoadAssetsAsync";
}

internal sealed record CodeAssetSourceLocation(string FilePath, int Line, int Column);
internal sealed record SerializedCodeField(string CodeNodeId, string FieldName, CodeAssetSourceLocation Location);
internal sealed record CodeAssetLoadReference(string CodeNodeId, string Api, string? LookupKey, string Member,
    CodeAssetSourceLocation Location, string? RequestedType, bool HasDynamicTypeFilter, CodeAssetFieldLookup? FieldLookup = null,
    CodeAssetLoadKeySet? KeySet = null, string? KeyPattern = null, bool IsPotential = false,
    bool UsesSceneBuildIndex = false, int? SceneBuildIndex = null, string? BundleName = null);
internal sealed record CodeAssetFieldLookup(string CodeNodeId, string PropertyPath);
internal sealed record CodeAssetLoadKey(string? LookupKey, CodeAssetFieldLookup? FieldLookup);
internal sealed record CodeAssetLoadKeySet(IReadOnlyList<CodeAssetLoadKey>? Keys, int? MergeMode, CodeAssetFieldLookup? CollectionField = null);
internal sealed record AssetIdentity(string Guid, string Path);

// Unity writes these additional facts to Library; the two public graph formats stay unchanged.
internal sealed record UnityCodeAssetReferenceData(int SchemaVersion, string ProjectRoot, string AssetGraphSha256,
    IReadOnlyList<UnityAssetTypes> AssetTypes, IReadOnlyList<UnityScriptReference> ScriptReferences,
    IReadOnlyList<UnitySerializedReference> SerializedReferences, IReadOnlyList<CodeAssetDiagnostic> Diagnostics,
    IReadOnlyList<UnityAddressableAsset>? AddressableAssets = null, IReadOnlyList<UnitySerializedValue>? SerializedValues = null,
    IReadOnlyList<UnityBuildScene>? BuildScenes = null, IReadOnlyList<UnityAssetBundle>? AssetBundles = null);
internal sealed record UnityBuildScene(string AssetGuid, string Path, int BuildIndex);
internal sealed record UnityAssetBundle(string BundleName, string AssetGuid, string Path, IReadOnlyList<string>? LoadableTypes = null);
internal sealed record UnityAssetTypes(string AssetGuid, IReadOnlyList<string> LoadableTypes);
internal sealed record UnityScriptReference(string OwnerGuid, string CodeNodeId, string ScriptPath, string ObjectPath);
internal sealed record UnitySerializedReference(string OwnerGuid, string CodeNodeId, string FieldName,
    string TargetGuid, string ObjectPath, string PropertyPath, string Kind = "SerializedField");
internal sealed record UnityAddressableAsset(string AssetGuid, IReadOnlyList<string> Keys, IReadOnlyList<string> LoadableTypes);
internal sealed record UnitySerializedValue(string OwnerGuid, string CodeNodeId, string PropertyPath,
    string Value, string ObjectPath, string Kind);
internal sealed record UnityRuntimeAssetData(int SchemaVersion, string ProjectRoot, string AssetGraphSha256, string AssetSnapshotSha256,
    IReadOnlyList<UnityRuntimeSourceHash> SourceHashes, IReadOnlyList<UnityRuntimeAssetReference> References, IReadOnlyList<CodeAssetDiagnostic> Diagnostics,
    string? CompilationManifestSha256 = null, IReadOnlyList<UnityRuntimeCompilationInputHash>? CompilationInputHashes = null);
internal sealed record UnityRuntimeCompilationInputHash(string FilePath, string Sha256);
internal sealed record UnityRuntimeSourceHash(string CodeFilePath, string Sha256);
internal sealed record UnityRuntimeAssetReference(string Api, string LookupKey, string AssetGuid,
    string CodeFilePath, string SourceSha256, int Line, int Column);
