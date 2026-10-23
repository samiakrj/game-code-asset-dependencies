using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CodeGraphExtractor;

internal static class RuntimeCodeAssetEdgeImporter
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false
    };

    internal static CodeAssetEdgeDocument MergeObservedEdges(CodeAssetEdgeDocument document, IReadOnlyList<CSharpCompilation> compilations,
        string projectPath, string scanHash, IReadOnlyList<AssetIdentity> assets, CodeGraph codeGraph, CancellationToken cancellationToken)
    {
        try { return MergeValidatedObservations(document, compilations, projectPath, scanHash, assets, codeGraph, cancellationToken); }
        catch (Exception exception) when (exception is JsonException or InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return document with { Diagnostics = document.Diagnostics.Append(new CodeAssetDiagnostic("InvalidRuntimeCapture",
                "Optional runtime observations were ignored: " + exception.Message)).ToArray() };
        }
    }

    private static CodeAssetEdgeDocument MergeValidatedObservations(CodeAssetEdgeDocument document, IReadOnlyList<CSharpCompilation> compilations,
        string projectPath, string scanHash, IReadOnlyList<AssetIdentity> assets, CodeGraph codeGraph, CancellationToken cancellationToken)
    {
        var runtimePath = UnityProjectPaths.GetRuntimeAssetReferencesPath(projectPath);
        if (!File.Exists(runtimePath)) return document;
        var capture = JsonSerializer.Deserialize<UnityRuntimeAssetData>(File.ReadAllBytes(runtimePath), Options)
            ?? throw new InvalidDataException("Runtime asset capture is empty.");
        if (capture.References.Any(reference => reference is null) || capture.Diagnostics.Any(diagnostic => diagnostic is null)
            || capture.SourceHashes.Any(source => source is null))
            throw new InvalidDataException("Runtime capture arrays must not contain null entries.");
        if (capture.SchemaVersion != 3 || capture.AssetGraphSha256 != scanHash
            || !UnityProjectPaths.ProjectPathComparer.Equals(Path.GetFullPath(capture.ProjectRoot), projectPath))
            return document with { Diagnostics = document.Diagnostics.Append(new CodeAssetDiagnostic("StaleRuntimeCapture",
                "Runtime observations use an older capture format or belong to a different project or asset scan. Capture a new Play session.")).ToArray() };
        if (string.IsNullOrWhiteSpace(capture.CompilationManifestSha256) || capture.CompilationInputHashes is null
            || capture.CompilationInputHashes.Any(input => input is null))
            throw new InvalidDataException("Runtime capture has no valid compilation fingerprint. Capture a new Play session.");
        if (capture.CompilationManifestSha256 != RuntimeCaptureSnapshot.ReadCompilationManifestHash(projectPath)
            || !RuntimeCaptureSnapshot.CompilationInputsMatch(capture.CompilationInputHashes))
            return document with { Diagnostics = document.Diagnostics.Append(new CodeAssetDiagnostic("StaleRuntimeCompilation",
                "Unity compilation settings or compiler inputs changed after capture. Capture a new Play session.")).ToArray() };
        if (!RuntimeCaptureSnapshot.SourcesMatch(projectPath, capture.SourceHashes)
            || capture.AssetSnapshotSha256 != RuntimeCaptureSnapshot.ReadAssetStamp(projectPath, assets))
            return document with { Diagnostics = document.Diagnostics.Append(new CodeAssetDiagnostic("StaleRuntimeSource",
                "Project scripts or scanned assets changed after capture. Capture a new Play session.")).ToArray() };
        var edges = document.Edges.ToList();
        var diagnostics = document.Diagnostics.Concat(capture.Diagnostics).ToList();
        var codeIds = codeGraph.Nodes.Select(node => node.Id).ToHashSet(StringComparer.Ordinal);
        var assetGuids = assets.Select(asset => asset.Guid).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sourceHashes = new Dictionary<string, string>(UnityProjectPaths.ProjectPathComparer);
        foreach (var observation in capture.References)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AddObservedEdge(observation, compilations, projectPath, assetGuids, codeIds, sourceHashes, edges, diagnostics, cancellationToken);
        }
        return CodeAssetEdgeExtractor.CreateOrderedDocument(edges, diagnostics);
    }

    private static void AddObservedEdge(UnityRuntimeAssetReference observation, IReadOnlyList<CSharpCompilation> compilations,
        string projectPath, HashSet<string> assetGuids, HashSet<string> codeIds, Dictionary<string, string> sourceHashes,
        List<CodeAssetEdge> edges, List<CodeAssetDiagnostic> diagnostics, CancellationToken cancellationToken)
    {
        void Diagnose(string code, string message) => diagnostics.Add(new CodeAssetDiagnostic(code, message,
            observation.AssetGuid, CodeFilePath: observation.CodeFilePath, Line: observation.Line));
        if (!assetGuids.Contains(observation.AssetGuid))
        {
            Diagnose("RuntimeTargetUnresolved", "The observed asset is outside the asset graph.");
            return;
        }
        if (!(observation.CodeFilePath.StartsWith("Assets/", StringComparison.Ordinal) || observation.CodeFilePath.StartsWith("Packages/", StringComparison.Ordinal))
            || observation.CodeFilePath.Contains('\\')
            || observation.CodeFilePath.Split('/').Any(part => part is ".." or "." or ""))
            throw new InvalidDataException("Runtime source paths must be project asset or package files.");
        var sourcePath = UnityProjectPaths.ResolveProjectFilePath(projectPath, observation.CodeFilePath);
        if (!sourceHashes.TryGetValue(sourcePath, out var actualHash))
        {
            actualHash = File.Exists(sourcePath) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(sourcePath))).ToLowerInvariant() : "";
            sourceHashes.Add(sourcePath, actualHash);
        }
        if (actualHash.Length != 64 || actualHash != observation.SourceSha256)
        {
            Diagnose("StaleRuntimeSource", "The observed source file changed after capture. Capture a new Play session.");
            return;
        }
        var sourceContexts = compilations.SelectMany(compilation => compilation.SyntaxTrees
            .Where(tree => UnityProjectPaths.ProjectPathComparer.Equals(tree.FilePath, sourcePath))
            .Select(tree => (Compilation: compilation, Tree: tree))).ToArray();
        if (sourceContexts.Length != 1 || observation.Line <= 0 || observation.Line > sourceContexts[0].Tree.GetText(cancellationToken).Lines.Count)
        {
            Diagnose("RuntimeSourceUnresolved", "The observed location does not identify one compiled source file.");
            return;
        }
        var context = sourceContexts[0];
        var line = context.Tree.GetText(cancellationToken).Lines[observation.Line - 1];
        var position = line.Start + Math.Clamp(observation.Column - 1, 0, line.Span.Length);
        var member = context.Compilation.GetSemanticModel(context.Tree).GetEnclosingSymbol(position, cancellationToken);
        var type = member as INamedTypeSymbol ?? member?.ContainingType;
        var nodeId = type is null ? null : RoslynCodeGraphBuilder.CreateTypeId(type.OriginalDefinition);
        if (nodeId is null || !codeIds.Contains(nodeId))
        {
            Diagnose("RuntimeSourceUnresolved", "The observed caller is outside the code graph.");
            return;
        }
        edges.Add(new CodeAssetEdge(nodeId, observation.AssetGuid, CodeAssetRelationships.LoadsAsset, observation.CodeFilePath,
            [new CodeAssetReferenceSite("Runtime." + observation.Api, Member: member?.GetDocumentationCommentId(),
                Line: observation.Line, Column: observation.Column > 0 ? observation.Column : null, LookupKey: observation.LookupKey)]));
    }
}
