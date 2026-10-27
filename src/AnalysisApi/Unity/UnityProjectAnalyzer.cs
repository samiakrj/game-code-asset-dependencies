using System.Diagnostics;
using System.Text.Json;
using AnalysisApi.Shared;
using CodeGraphExtractor;

namespace AnalysisApi.Unity;

/// <summary>Runs Unity and Roslyn extraction, then publishes the completed graph files with their project.</summary>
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
        request.RuntimeCapture is { } captureOptions
            ? AnalyzeProjectWithRuntimeValuesAsync(request, captureOptions, cancellationToken)
            : ExtractProjectAsync(request, UnityBatchExports.All, cancellationToken);

    public UnityEditorStatus GetEditorStatus(string projectPath)
    {
        var project = OpenProject(projectPath);
        return unityEditorRunner.ReadEditorStatus(project.RootPath);
    }

    private async Task<ExtractionResult> AnalyzeProjectWithRuntimeValuesAsync(UnityProjectRequest request,
        UnityRuntimeCaptureOptions options, CancellationToken cancellationToken)
    {
        ValidateCaptureRequest(new UnityRuntimeCaptureRequest(request.ProjectPath, request.UnityEditorPath, options.ScenePath, options.MaxDurationSeconds));
        var (project, editorPath) = PrepareExtraction(request);
        using var projectLock = AcquireProjectLock(project);
        EnsureCaptureIsInactive(project.RootPath);
        using var pendingFiles = UnityGraphFiles.CreatePending(project.RootPath, UnityBatchExports.All, logger);
        var assetGraphPath = pendingFiles.GetGraphFilePath(GraphFileKind.AssetGraph);
        var stopwatch = Stopwatch.StartNew();
        try
        {
            await unityEditorRunner.RunEditorCommandAsync(project.RootPath, editorPath, new UnityEditorCommand("connect"), cancellationToken);
            await unityEditorRunner.RunBatchExportAsync(project.RootPath, editorPath, UnityBatchExports.All, assetGraphPath, cancellationToken);
            var capture = await unityEditorRunner.RunEditorCommandAsync(project.RootPath, editorPath,
                new UnityEditorCommand("startCapture", AssetGraphPath: assetGraphPath, ScenePath: options.ScenePath,
                    MaxDurationSeconds: options.MaxDurationSeconds), cancellationToken);
            await WaitForCaptureCompletionAsync(project.RootPath, capture.CaptureId, options.MaxDurationSeconds, cancellationToken);
            await unityEditorRunner.RunBatchExportAsync(project.RootPath, editorPath,
                UnityBatchExports.CompilationManifest | UnityBatchExports.CodeAssetReferences, assetGraphPath, cancellationToken);
            var (codeGraph, edges) = await ExtractCodeGraphWithOptionalEdgesAsync(project.RootPath, pendingFiles, true, cancellationToken);
            var assets = SummarizeAssetGraph(assetGraphPath);
            await CloseOwnedEditorAsync(project.RootPath, editorPath);
            pendingFiles.Publish(cancellationToken);
            return new ExtractionResult(project.RootPath, editorPath, assets, codeGraph, edges, stopwatch.Elapsed.TotalSeconds);
        }
        finally
        {
            await FinishRuntimeSessionAsync(project.RootPath, editorPath);
        }
    }

    private async Task WaitForCaptureCompletionAsync(string projectPath, string? captureId, int durationSeconds, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(captureId)) throw new InvalidDataException("Update the exporter package: Unity returned no capture ID.");
        var deadline = DateTimeOffset.UtcNow.AddSeconds(durationSeconds + 180);
        while (DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var status = unityEditorRunner.ReadEditorStatus(projectPath);
            if (status.CaptureId == captureId && status.CaptureState == "completed") return;
            if (status.CaptureId == captureId && status.CaptureState == "failed")
                throw new InvalidOperationException(status.Error ?? "Unity could not finish runtime capture.");
            await Task.Delay(100, cancellationToken);
        }
        throw new InvalidOperationException("Unity did not finish runtime capture. Check its log for compilation errors or blocked gameplay.");
    }

    private async Task FinishRuntimeSessionAsync(string projectPath, string editorPath)
    {
        try
        {
            await StopCaptureAndWaitAsync(projectPath, editorPath, CancellationToken.None);
            await CloseOwnedEditorAsync(projectPath, editorPath);
        }
        catch (Exception exception) { logger.LogWarning(exception, "Could not finish cleanup after runtime analysis."); }
    }

    public async Task<UnityRuntimeCaptureResult> StartRuntimeCaptureAsync(UnityRuntimeCaptureRequest request, CancellationToken cancellationToken)
    {
        ValidateCaptureRequest(request);
        var (project, editorPath) = PrepareExtraction(new UnityProjectRequest(request.ProjectPath, request.UnityEditorPath));
        using var projectLock = AcquireProjectLock(project);
        EnsureCaptureIsInactive(project.RootPath);
        using var pendingFiles = UnityGraphFiles.CreatePending(project.RootPath, UnityBatchExports.All, logger);
        try
        {
            await unityEditorRunner.RunEditorCommandAsync(project.RootPath, editorPath, new UnityEditorCommand("connect"), cancellationToken);
            var graphs = await ExtractGraphFilesAsync(project, editorPath, UnityBatchExports.All, pendingFiles, cancellationToken);
            var capture = await unityEditorRunner.RunEditorCommandAsync(project.RootPath, editorPath,
                new UnityEditorCommand("startCapture", AssetGraphPath: graphs.AssetGraph!.FilePath,
                    ScenePath: request.ScenePath, MaxDurationSeconds: request.MaxDurationSeconds), cancellationToken);
            pendingFiles.Publish(cancellationToken);
            return new UnityRuntimeCaptureResult(capture, graphs);
        }
        catch
        {
            await FinishRuntimeSessionAsync(project.RootPath, editorPath);
            throw;
        }
    }

    public async Task<UnityRuntimeCaptureResult> StopRuntimeCaptureAsync(UnityProjectRequest request, CancellationToken cancellationToken)
    {
        var (project, editorPath) = PrepareExtraction(request);
        using var projectLock = AcquireProjectLock(project);
        await StopCaptureAndWaitAsync(project.RootPath, editorPath, cancellationToken);
        var capture = unityEditorRunner.ReadEditorStatus(project.RootPath);
        if (capture.CaptureState != "completed")
        {
            await CloseOwnedEditorAsync(project.RootPath, editorPath);
            throw new InvalidOperationException(capture.Error ?? "Unity did not complete runtime capture.");
        }
        const UnityBatchExports exports = UnityBatchExports.CompilationManifest | UnityBatchExports.CodeAssetReferences;
        using var pendingFiles = UnityGraphFiles.CreatePending(project.RootPath, exports, logger);
        var graphs = await ExtractGraphFilesAsync(project, editorPath, exports, pendingFiles, cancellationToken);
        await CloseOwnedEditorAsync(project.RootPath, editorPath);
        capture = unityEditorRunner.ReadEditorStatus(project.RootPath);
        pendingFiles.Publish(cancellationToken);
        return new UnityRuntimeCaptureResult(capture, graphs);
    }

    private async Task StopCaptureAndWaitAsync(string projectPath, string editorPath, CancellationToken cancellationToken)
    {
        await unityEditorRunner.RunEditorCommandAsync(projectPath, editorPath, new UnityEditorCommand("stopCapture"), cancellationToken);
        var deadline = DateTimeOffset.UtcNow.AddMinutes(2);
        var capture = unityEditorRunner.ReadEditorStatus(projectPath);
        while (capture.CaptureState is "starting" or "capturing" or "stopping")
        {
            if (DateTimeOffset.UtcNow > deadline)
                throw new ApiProblemException(409, "Unity has not stopped capture yet.", "Wait for the Play Mode transition to finish before retrying.");
            await Task.Delay(100, cancellationToken);
            capture = unityEditorRunner.ReadEditorStatus(projectPath);
        }
    }

    private async Task CloseOwnedEditorAsync(string projectPath, string editorPath)
    {
        var status = unityEditorRunner.ReadEditorStatus(projectPath);
        if (status.IsConnected && status.IsApiOwnedEditor && !status.IsPlaying && !status.IsCapturing)
            await unityEditorRunner.RunEditorCommandAsync(projectPath, editorPath, new UnityEditorCommand("close"), CancellationToken.None);
    }

    private static void ValidateCaptureRequest(UnityRuntimeCaptureRequest request)
    {
        if (request.MaxDurationSeconds is < 1 or > 3600)
            throw new ApiProblemException(400, "Invalid runtime capture duration.", "maxDurationSeconds must be between 1 and 3600.");
        if (request.ScenePath is { } scenePath && (string.IsNullOrWhiteSpace(scenePath)
            || !(scenePath.StartsWith("Assets/", StringComparison.Ordinal) || scenePath.StartsWith("Packages/", StringComparison.Ordinal))
            || !scenePath.EndsWith(".unity", StringComparison.OrdinalIgnoreCase) || scenePath.Split('/').Any(segment => segment is ".." or ".") || scenePath.Contains('\\')))
            throw new ApiProblemException(400, "Invalid capture scene.", "scenePath must name a saved .unity scene under Assets/ or Packages/.");
    }

    private void EnsureCaptureIsInactive(string projectPath)
    {
        var status = unityEditorRunner.ReadEditorStatus(projectPath);
        if (status.IsPlaying || status.IsCapturing || status.CaptureState is "starting" or "capturing" or "stopping")
            throw new ApiProblemException(409, "The Editor is playing or capturing runtime values.", "Stop capture or Play Mode before starting another analysis.");
    }

    private async Task<ExtractionResult> ExtractProjectAsync(UnityProjectRequest request, UnityBatchExports exports,
        CancellationToken cancellationToken)
    {
        if (request.RuntimeCapture is not null)
            throw new ApiProblemException(400, "Runtime capture is only supported by full analysis.", "Pass runtimeCapture to POST /api/unity/analysis.");
        var (project, editorPath) = PrepareExtraction(request);
        using var projectLock = AcquireProjectLock(project);
        EnsureCaptureIsInactive(project.RootPath);
        return await ExtractPreparedProjectAsync(project, editorPath, exports, cancellationToken);
    }

    private async Task<ExtractionResult> ExtractPreparedProjectAsync(UnityProject project, string editorPath,
        UnityBatchExports exports, CancellationToken cancellationToken)
    {
        using var pendingFiles = UnityGraphFiles.CreatePending(project.RootPath, exports, logger);
        var result = await ExtractGraphFilesAsync(project, editorPath, exports, pendingFiles, cancellationToken);
        pendingFiles.Publish(cancellationToken);
        return result;
    }

    private async Task<ExtractionResult> ExtractGraphFilesAsync(UnityProject project, string editorPath,
        UnityBatchExports exports, UnityGraphFiles pendingFiles, CancellationToken cancellationToken)
    {
        var assetGraphPath = pendingFiles.GetGraphFilePath(GraphFileKind.AssetGraph);
        var exportsAssets = exports.HasFlag(UnityBatchExports.AssetGraph);
        var exportsCode = exports.HasFlag(UnityBatchExports.CompilationManifest);
        var exportsEdges = exports.HasFlag(UnityBatchExports.CodeAssetReferences);
        if (exportsEdges && !File.Exists(assetGraphPath) && !exportsAssets)
            throw new ApiProblemException(StatusCodes.Status409Conflict, "The asset graph has not been generated.",
                "Run POST /api/unity/asset-graph or POST /api/unity/analysis before generating edges.");
        var stopwatch = Stopwatch.StartNew();
        await unityEditorRunner.RunBatchExportAsync(project.RootPath, editorPath, exports,
            exportsAssets || exportsEdges ? assetGraphPath : null, cancellationToken);
        AssetGraphSummary? assetGraphSummary = exportsAssets ? SummarizeAssetGraph(assetGraphPath) : null;
        CodeGraphSummary? codeGraphSummary = null;
        CodeAssetEdgesSummary? edgeSummary = null;
        if (exportsCode)
            (codeGraphSummary, edgeSummary) = await ExtractCodeGraphWithOptionalEdgesAsync(project.RootPath, pendingFiles, exportsEdges, cancellationToken);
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

    private (UnityProject Project, string EditorPath) PrepareExtraction(UnityProjectRequest request)
    {
        var project = OpenProject(request.ProjectPath);
        if (!IsExporterPackageInstalled(project.RootPath))
            throw new ApiProblemException(StatusCodes.Status400BadRequest, "The exporter package is not installed.",
                $"Add the {ExporterPackageName} package from this repository's unity/ folder to the project with Unity Package Manager.");
        return (project, ResolveEditorPath(project, request.UnityEditorPath));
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
