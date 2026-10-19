namespace CodeGraphExtractor;

/// <summary>Cross-graph edges only; endpoint IDs belong to the existing code and asset graphs.</summary>
public sealed record CodeAssetEdgeDocument(
    int SchemaVersion, IReadOnlyList<CodeAssetEdge> Edges, IReadOnlyList<CodeAssetDiagnostic> Diagnostics);

public sealed record CodeAssetEdge(
    string SourceNodeId, string TargetNodeId, string Relationship, string CodeFilePath,
    IReadOnlyList<CodeAssetReferenceSite> Sites);

public sealed record CodeAssetReferenceSite(
    string Kind, string? OwnerAssetGuid = null, string? ObjectPath = null, string? PropertyPath = null,
    string? Member = null, int? Line = null, int? Column = null, string? LookupKey = null, bool EditorOnly = false);

public sealed record CodeAssetDiagnostic(
    string Code, string Message, string? AssetGuid = null, string? CodeNodeId = null,
    string? CodeFilePath = null, string? PropertyPath = null);

public static class CodeAssetRelationships
{
    public const string UsesScript = "UsesScript";
    public const string ReferencesAsset = "ReferencesAsset";
    public const string LoadsAsset = "LoadsAsset";
}

internal sealed record CodeAssetSourceLocation(string FilePath, int Line, int Column);
internal sealed record SerializedCodeField(string CodeNodeId, string FieldName, CodeAssetSourceLocation Location);
internal sealed record CodeAssetLoadReference(string CodeNodeId, string Api, string? LookupKey, string Member,
    CodeAssetSourceLocation Location, string? RequestedType, bool HasDynamicTypeFilter);
internal sealed record AssetIdentity(string Guid, string Path);

// Unity writes these additional facts to Library; the two public graph formats stay unchanged.
internal sealed record UnityCodeAssetReferenceData(int SchemaVersion, string ProjectRoot, string AssetGraphSha256,
    IReadOnlyList<UnityAssetTypes> AssetTypes, IReadOnlyList<UnityScriptReference> ScriptReferences,
    IReadOnlyList<UnitySerializedReference> SerializedReferences, IReadOnlyList<CodeAssetDiagnostic> Diagnostics);
internal sealed record UnityAssetTypes(string AssetGuid, IReadOnlyList<string> LoadableTypes);
internal sealed record UnityScriptReference(string OwnerGuid, string CodeNodeId, string ScriptPath, string ObjectPath);
internal sealed record UnitySerializedReference(string OwnerGuid, string CodeNodeId, string FieldName,
    string TargetGuid, string ObjectPath, string PropertyPath);
