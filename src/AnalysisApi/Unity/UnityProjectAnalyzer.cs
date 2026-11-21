using System.Diagnostics;
using System.Text.Json;
using AnalysisApi.Shared;
using CodeGraphExtractor;

namespace AnalysisApi.Unity;

/// <summary>Installs a missing Unity exporter, runs Unity and Roslyn extraction, and publishes the completed graphs.</summary>
public sealed class UnityProjectAnalyzer(
    UnityEditorLocator editorLocator, IUnityEditorRunner unityEditorRunner, ProjectAnalysisLocks analysisLocks,
    ILogger<UnityProjectAnalyzer> logger)
{
    public const string ExporterPackageName = "com.gamedev.asset-dependency-visualizer";

    public UnityProjectInfo GetProjectInfo(string projectPath)
    {
        var project = OpenProject(projectPath);
        using var projectLock = AcquireProjectLock(project);
        var graphDirectory = UnityGraphFiles.GetPublishedDirectory(project.RootPath);
        return new UnityProjectInfo(project.RootPath, project.UnityVersion,
            editorLocator.FindEditor(project.UnityVersion)?.ExecutablePath, IsExporterPackageInstalled(project.RootPath),
            DescribeGeneratedFile(UnityGraphFiles.GetGraphFilePath(graphDirectory, GraphFileKind.AssetGraph)),
            DescribeGeneratedFile(UnityGraphFiles.GetGraphFilePath(graphDirectory, GraphFileKind.CodeGraph)),
            DescribeGeneratedFile(UnityGraphFiles.GetGraphFilePath(graphDirectory, GraphFileKind.CodeAssetEdges)));
    }

    public FileStream OpenGeneratedGraph(string projectPath, GraphFileKind kind)
    {
        var project = OpenProject(projectPath);
        using var projectLock = AcquireProjectLock(project);
        var graphPath = UnityGraphFiles.GetGraphFilePath(UnityGraphFiles.GetPublishedDirectory(project.RootPath), kind);
        if (!File.Exists(graphPath))
            throw new ApiProblemException(StatusCodes.Status404NotFound, "The graph has not been generated.",
                $"No {kind} exists for this project yet. Run the matching POST /api/unity endpoint first.");
        // Open before releasing the lock. A later publication can delete the old directory while this response streams.
        return new FileStream(graphPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
    }

    public Task<ExtractionResult> ExtractAssetGraphAsync(UnityProjectRequest request, CancellationToken cancellationToken) =>
        ExtractProjectAsync(request, UnityBatchExports.AssetGraph, cancellationToken);

    public Task<ExtractionResult> ExtractCodeGraphAsync(UnityProjectRequest request, CancellationToken cancellationToken) =>
        ExtractProjectAsync(request, UnityBatchExports.CompilationManifest, cancellationToken);

    public Task<ExtractionResult> ExtractCodeAssetEdgesAsync(UnityProjectRequest request, CancellationToken cancellationToken) =>
        ExtractProjectAsync(request, UnityBatchExports.CompilationManifest | UnityBatchExports.CodeAssetReferences, cancellationToken);

    public Task<ExtractionResult> AnalyzeProjectAsync(UnityProjectRequest request, CancellationToken cancellationToken) =>
        ExtractProjectAsync(request, UnityBatchExports.All, cancellationToken);

    private async Task<ExtractionResult> ExtractProjectAsync(UnityProjectRequest request, UnityBatchExports exports,
        CancellationToken cancellationToken)
    {
        var project = OpenProject(request.ProjectPath);
        var editorPath = ResolveEditorPath(project, request.UnityEditorPath);
        using var projectLock = AcquireProjectLock(project);
        if (unityEditorRunner.ReadEditorStatus(project.RootPath).IsPlaying)
            throw new ApiProblemException(409, "The Editor is playing.", "Stop Play Mode before starting analysis.");
        using var pendingFiles = UnityGraphFiles.CreatePending(project.RootPath, exports, logger);
        var assetGraphPath = pendingFiles.GetGraphFilePath(GraphFileKind.AssetGraph);
        var exportsAssets = exports.HasFlag(UnityBatchExports.AssetGraph);
        var exportsCode = exports.HasFlag(UnityBatchExports.CompilationManifest);
        var exportsEdges = exports.HasFlag(UnityBatchExports.CodeAssetReferences);
        if (exportsEdges && !File.Exists(assetGraphPath) && !exportsAssets)
            throw new ApiProblemException(StatusCodes.Status409Conflict, "The asset graph has not been generated.",
                "Run POST /api/unity/asset-graph or POST /api/unity/analysis before generating edges.");
        var stopwatch = Stopwatch.StartNew();
        EnsureExporterPackageInstalled(project.RootPath, cancellationToken);
        await unityEditorRunner.RunBatchExportAsync(project.RootPath, editorPath, exports,
            exportsAssets || exportsEdges ? assetGraphPath : null, cancellationToken);
        AssetGraphSummary? assetGraphSummary = exportsAssets ? SummarizeAssetGraph(assetGraphPath) : null;
        CodeGraphSummary? codeGraphSummary = null;
        CodeAssetEdgesSummary? edgeSummary = null;
        if (exportsCode)
            (codeGraphSummary, edgeSummary) = await ExtractCodeGraphWithOptionalEdgesAsync(project.RootPath, pendingFiles, exportsEdges, cancellationToken);
        pendingFiles.Publish(cancellationToken);
        return new ExtractionResult(project.RootPath, editorPath, assetGraphSummary, codeGraphSummary, edgeSummary, stopwatch.Elapsed.TotalSeconds);
    }

    private static async Task<(CodeGraphSummary CodeGraph, CodeAssetEdgesSummary? Edges)> ExtractCodeGraphWithOptionalEdgesAsync(
        string projectPath, UnityGraphFiles pendingFiles, bool exportsEdges, CancellationToken cancellationToken)
    {
        var extractor = new UnityEditorCodeGraphExtractor();
        var (codeGraph, edgeDocument) = exportsEdges
            ? extractor.ExtractCodeGraphWithAssetEdges(projectPath, pendingFiles.GetGraphFilePath(GraphFileKind.AssetGraph), cancellationToken)
            : (extractor.ExtractCodeGraph(projectPath, cancellationToken), (CodeAssetEdgeDocument?)null);
        var codeGraphPath = pendingFiles.GetGraphFilePath(GraphFileKind.CodeGraph);
        await CodeGraphJsonSerializer.WriteCodeGraphToFileAsync(codeGraph, codeGraphPath, cancellationToken);
        var codeGraphSummary = new CodeGraphSummary(codeGraphPath, codeGraph.Nodes.Count, codeGraph.Edges.Count, codeGraph.FileEdges.Count);
        if (edgeDocument is null) return (codeGraphSummary, null);
        var edgePath = pendingFiles.GetGraphFilePath(GraphFileKind.CodeAssetEdges);
        await CodeGraphJsonSerializer.WriteCodeAssetEdgesToFileAsync(edgeDocument, edgePath, cancellationToken);
        return (codeGraphSummary, new CodeAssetEdgesSummary(edgePath, edgeDocument.Edges.Count, edgeDocument.Diagnostics.Count));
    }

    private void EnsureExporterPackageInstalled(string projectPath, CancellationToken cancellationToken)
    {
        if (IsExporterPackageInstalled(projectPath)) return;
        cancellationToken.ThrowIfCancellationRequested();
        try { UnityEditorCommandClient.ThrowIfProjectIsOpen(projectPath); }
        catch (ApiProblemException exception) when (exception.StatusCode == StatusCodes.Status409Conflict)
        {
            throw new ApiProblemException(409, "Close Unity for initial exporter setup.",
                "Close this project's Editor and retry. The API will install its exporter automatically before launching Unity.");
        }
        var sourcePath = Path.Combine(AppContext.BaseDirectory, "UnityExporter");
        if (!File.Exists(Path.Combine(sourcePath, "package.json")))
            throw new ApiProblemException(500, "The bundled Unity exporter is missing.",
                "Rebuild or republish the Analysis API with its UnityExporter folder.");
        var packagePath = Path.Combine(projectPath, "Packages", ExporterPackageName);
        var stagingPath = Path.Combine(UnityProjectPaths.GetDataDirectory(projectPath), "exporter-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var sourceFile in Directory.EnumerateFiles(sourcePath, "*", SearchOption.AllDirectories))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var destinationFile = Path.Combine(stagingPath, Path.GetRelativePath(sourcePath, sourceFile));
                Directory.CreateDirectory(Path.GetDirectoryName(destinationFile)!);
                File.Copy(sourceFile, destinationFile);
            }
            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.GetDirectoryName(packagePath)!);
            Directory.Move(stagingPath, packagePath);
            logger.LogInformation("Installed the Unity exporter in {PackagePath}.", packagePath);
        }
        finally
        {
            if (Directory.Exists(stagingPath)) Directory.Delete(stagingPath, recursive: true);
        }
    }

    private static UnityProject OpenProject(string projectPath)
    {
        if (string.IsNullOrWhiteSpace(projectPath))
            throw new ApiProblemException(StatusCodes.Status400BadRequest, "A project path is required.", "Pass the Unity project folder as projectPath.");
        // Check before probing the filesystem: UNC paths can authenticate to a remote server on Windows.
        if (projectPath.Replace('\\', '/').StartsWith("//", StringComparison.Ordinal))
            throw new ApiProblemException(StatusCodes.Status400BadRequest, "A local project path is required.",
                "The Analysis API does not open network or device paths. Use a project on a local drive.");
        string projectRootPath;
        try { projectRootPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectPath)); }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new ApiProblemException(StatusCodes.Status400BadRequest, "The project path is invalid.", exception.Message);
        }
        if (OperatingSystem.IsWindows() && new DriveInfo(Path.GetPathRoot(projectRootPath)!).DriveType == DriveType.Network)
            throw new ApiProblemException(StatusCodes.Status400BadRequest, "A local project path is required.",
                "The Analysis API does not open projects on mapped network drives. Use a project on a local drive.");
        if (!UnityProjectPaths.IsUnityProject(projectRootPath))
            throw new ApiProblemException(StatusCodes.Status400BadRequest, "The folder is not a Unity project.",
                $"'{projectRootPath}' has no ProjectSettings/ProjectVersion.txt.");
        return new UnityProject(projectRootPath, UnityProjectPaths.ReadEditorVersion(projectRootPath));
    }

    private string ResolveEditorPath(UnityProject project, string? requestedEditorPath)
    {
        if (!string.IsNullOrWhiteSpace(requestedEditorPath))
            return File.Exists(requestedEditorPath) ? Path.GetFullPath(requestedEditorPath)
                : throw new ApiProblemException(StatusCodes.Status400BadRequest, "The Unity Editor was not found.",
                    $"'{requestedEditorPath}' does not exist.");
        return editorLocator.FindEditor(project.UnityVersion)?.ExecutablePath
            ?? throw new ApiProblemException(StatusCodes.Status400BadRequest, "The project's Unity Editor is not installed.",
                $"Unity {project.UnityVersion} was not found in Unity Hub's folders. Install it or pass unityEditorPath.");
    }

    private IDisposable AcquireProjectLock(UnityProject project) => analysisLocks.TryAcquire(project.RootPath)
        ?? throw new ApiProblemException(StatusCodes.Status409Conflict, "The project is already being analyzed.",
            "Wait for the running extraction to finish before reading results or starting another extraction for this project.");

    private static bool IsExporterPackageInstalled(string projectRootPath)
    {
        if (Directory.Exists(Path.Combine(projectRootPath, "Packages", ExporterPackageName))) return true;
        var packageManifestPath = Path.Combine(projectRootPath, "Packages", "manifest.json");
        if (!File.Exists(packageManifestPath)) return false;
        try
        {
            using var packageManifest = JsonDocument.Parse(File.ReadAllText(packageManifestPath));
            return packageManifest.RootElement.TryGetProperty("dependencies", out var dependencies)
                && dependencies.ValueKind == JsonValueKind.Object && dependencies.TryGetProperty(ExporterPackageName, out _);
        }
        catch (JsonException) { return false; }
    }

    private static AssetGraphSummary SummarizeAssetGraph(string assetGraphPath)
    {
        using var assetGraph = JsonDocument.Parse(File.ReadAllBytes(assetGraphPath));
        return new AssetGraphSummary(assetGraphPath, assetGraph.RootElement.GetProperty("items").GetArrayLength());
    }

    private static GeneratedFileInfo? DescribeGeneratedFile(string filePath) =>
        File.Exists(filePath) ? new GeneratedFileInfo(filePath, File.GetLastWriteTimeUtc(filePath)) : null;

    private sealed record UnityProject(string RootPath, string UnityVersion);
}
