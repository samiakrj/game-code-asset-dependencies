using System.Diagnostics;
using System.Text.Json;
using AnalysisApi.Shared;
using CodeGraphExtractor;

namespace AnalysisApi.Unity;

/// <summary>
/// Installs a missing exporter, runs Unity and Roslyn extraction, and publishes the completed graphs.
/// On request, removes the installed exporter and the saved analysis data.
/// </summary>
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
        var snapshot = GraphSnapshots.Read(graphDirectory);
        // The same plan as a full analysis decides the reported changes, so the report matches what Analyze does.
        var publishedDirectory = UnityGraphFiles.TryGetPublishedDirectory(project.RootPath);
        var plan = AnalysisPlan.Create(UnityBatchExports.All,
            publishedDirectory is null ? null : GraphSnapshots.Reusable(snapshot, project.UnityVersion),
            publishedDirectory, ProjectFingerprint.Compute(project.RootPath), project.RootPath);
        var changes = plan.IsCurrent ? ProjectChanges.None
            : plan.UnityExports == UnityBatchExports.None ? ProjectChanges.Code : ProjectChanges.Full;
        return new UnityProjectInfo(project.RootPath, project.UnityVersion,
            editorLocator.FindEditor(project.UnityVersion)?.ExecutablePath, IsExporterPackageInstalled(project.RootPath),
            DescribeGeneratedFile(UnityGraphFiles.GetGraphFilePath(graphDirectory, GraphFileKind.AssetGraph)),
            DescribeGeneratedFile(UnityGraphFiles.GetGraphFilePath(graphDirectory, GraphFileKind.CodeGraph)),
            DescribeGeneratedFile(UnityGraphFiles.GetGraphFilePath(graphDirectory, GraphFileKind.CodeAssetEdges)),
            snapshot, changes);
    }

    /// <summary>Compares one published graph with the same graph in the set that it replaced.</summary>
    public GraphDiff GetGraphDiff(string projectPath, GraphFileKind kind)
    {
        var project = OpenProject(projectPath);
        using var projectLock = AcquireProjectLock(project);
        var snapshot = GraphSnapshots.Read(UnityGraphFiles.GetPublishedDirectory(project.RootPath));
        if (snapshot?.PreviousId is not { } previousId || !Guid.TryParseExact(previousId, "N", out _))
            throw new ApiProblemException(StatusCodes.Status404NotFound, "No earlier graph set exists.",
                "Run another analysis after the project changes. The API compares the current and the replaced graph sets.");
        var previousPath = UnityGraphFiles.GetGraphFilePath(UnityGraphFiles.GetGenerationDirectory(project.RootPath, previousId), kind);
        var currentPath = UnityGraphFiles.GetGraphFilePath(UnityGraphFiles.GetGenerationDirectory(project.RootPath, snapshot.Id), kind);
        if (!File.Exists(previousPath) || !File.Exists(currentPath))
            throw new ApiProblemException(StatusCodes.Status404NotFound, "The graph is absent from a compared set.",
                $"Both the current and the replaced graph sets must contain a {kind}.");
        return GraphDiffs.Compare(kind, previousPath, currentPath, previousId, snapshot.Id);
    }

    /// <summary>
    /// Maps the files that a git source changed to nodes of one graph set. Runs no analysis.
    /// Uses the published set when <paramref name="snapshotId"/> is null.
    /// </summary>
    /// <remarks>
    /// Takes no project lock, so an analysis can start during the request. A published set never changes.
    /// Publication deletes a set only after two newer sets exist.
    /// </remarks>
    public GitChangeSet GetGitChanges(string projectPath, string source, string? snapshotId)
    {
        var project = OpenProject(projectPath);
        var graphDirectory = GetGraphSetDirectory(project.RootPath, snapshotId);
        return GitChangeSets.Read(project.RootPath, source, graphDirectory, snapshotId is not null);
    }

    /// <summary>Returns the directory of one graph set. Null selects the published set.</summary>
    private static string GetGraphSetDirectory(string projectRootPath, string? snapshotId)
    {
        if (snapshotId is null) return UnityGraphFiles.GetPublishedDirectory(projectRootPath);
        // Check the format before the ID becomes part of a path.
        if (!Guid.TryParseExact(snapshotId, "N", out _))
            throw new ApiProblemException(StatusCodes.Status400BadRequest, "The snapshot ID is invalid.",
                "Pass the snapshot ID from GET /api/unity/project or an analysis result.");
        var directory = UnityGraphFiles.GetGenerationDirectory(projectRootPath, snapshotId);
        return Directory.Exists(directory) ? directory : throw GitChangeSets.GraphSetRemoved();
    }

    /// <summary>Lists the newest 100 commits that changed files in the project folder.</summary>
    public IReadOnlyList<GitCommit> GetGitCommits(string projectPath) =>
        GitChangeSets.ReadCommits(OpenProject(projectPath).RootPath);

    /// <summary>Opens one graph of a graph set. Null <paramref name="snapshotId"/> selects the published set.</summary>
    public FileStream OpenGeneratedGraph(string projectPath, GraphFileKind kind, string? snapshotId = null)
    {
        var project = OpenProject(projectPath);
        using var projectLock = AcquireProjectLock(project);
        var graphPath = UnityGraphFiles.GetGraphFilePath(GetGraphSetDirectory(project.RootPath, snapshotId), kind);
        if (!File.Exists(graphPath))
            throw new ApiProblemException(StatusCodes.Status404NotFound, "The graph has not been generated.",
                $"No {kind} exists for this project yet. Run the matching POST /api/unity endpoint first.");
        // Open before releasing the lock. A later publication can delete the old directory while this response streams.
        return new FileStream(graphPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
    }

    /// <summary>
    /// Deletes <c>Library/CodeGraphExtractor/</c> with its graphs, snapshots, and Editor bridge files.
    /// Also removes the Roslyn results that this process keeps for the project. Succeeds when the folder is absent.
    /// </summary>
    public void DeleteProjectData(string projectPath)
    {
        var project = OpenProject(projectPath);
        using var projectLock = AcquireProjectLock(project);
        ThrowIfEditorIsOpenForCleanup(project.RootPath);
        codeGraphCache.Remove(project.RootPath);
        var dataDirectory = UnityProjectPaths.GetDataDirectory(project.RootPath);
        if (!Directory.Exists(dataDirectory)) return;
        DeleteProjectFiles(() =>
        {
            // Remove the pointer first. If a locked file stops the delete, the project then has no published set, not a broken one.
            File.Delete(UnityGraphFiles.GetPointerPath(project.RootPath));
            Directory.Delete(dataDirectory, recursive: true);
        });
        logger.LogInformation("Deleted the saved analysis data in {DataDirectory}.", dataDirectory);
    }

    /// <summary>
    /// Deletes the exporter folder that the API installed under <c>Packages/</c>.
    /// A package that <c>Packages/manifest.json</c> declares belongs to the project, so the API keeps it.
    /// </summary>
    public void RemoveExporterPackage(string projectPath)
    {
        var project = OpenProject(projectPath);
        using var projectLock = AcquireProjectLock(project);
        if (IsExporterPackageDeclared(project.RootPath))
            throw new ApiProblemException(StatusCodes.Status409Conflict, "The project declares the exporter package.",
                $"Packages/manifest.json lists {ExporterPackageName}, so the API did not install it. Remove it in Unity Package Manager.");
        var package = new DirectoryInfo(GetExporterPackagePath(project.RootPath));
        if (!package.Exists)
            throw new ApiProblemException(StatusCodes.Status404NotFound, "The project has no exporter.",
                $"Packages/{ExporterPackageName}/ does not exist.");
        // The API installs a copied folder. A link points to files that another tool or person manages.
        if (package.LinkTarget is not null)
            throw new ApiProblemException(StatusCodes.Status409Conflict, "The exporter folder is a link.",
                $"The API did not create Packages/{ExporterPackageName}/. Remove the link yourself.");
        ThrowIfEditorIsOpenForCleanup(project.RootPath);
        DeleteProjectFiles(() => package.Delete(recursive: true));
        logger.LogInformation("Removed the Unity exporter from {PackagePath}.", package.FullName);
    }

    // An open Editor loads the exporter and writes its bridge files under Library/CodeGraphExtractor/.
    private static void ThrowIfEditorIsOpenForCleanup(string projectRootPath)
    {
        try { UnityEditorCommandClient.ThrowIfProjectIsOpen(projectRootPath); }
        catch (ApiProblemException exception) when (exception.StatusCode == StatusCodes.Status409Conflict)
        {
            throw new ApiProblemException(StatusCodes.Status409Conflict, "Close Unity before cleanup.",
                "The open Editor uses the exporter and Library/CodeGraphExtractor/. Close this project's Editor and retry.");
        }
    }

    private static void DeleteProjectFiles(Action delete)
    {
        try { delete(); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ApiProblemException(StatusCodes.Status409Conflict, "The files could not be deleted.",
                exception.Message + " Close programs that use the project files and retry.");
        }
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
        var stopwatch = Stopwatch.StartNew();
        var stageTimer = new StageTimer();
        var git = stageTimer.Measure("git", () => GraphSnapshots.ReadGitState(project.RootPath));
        var fingerprint = stageTimer.Measure("fingerprint", () => ProjectFingerprint.Compute(project.RootPath, cancellationToken));
        var publishedDirectory = UnityGraphFiles.TryGetPublishedDirectory(project.RootPath);
        // A rebuild still copies forward compatible graphs that it does not create again. Only a normal request skips work.
        var compatible = publishedDirectory is null ? null : GraphSnapshots.Reusable(GraphSnapshots.Read(publishedDirectory), project.UnityVersion);
        var plan = AnalysisPlan.Create(exports, request.Rebuild ? null : compatible,
            publishedDirectory, fingerprint, project.RootPath);
        if (plan.IsCurrent) return CreateResult(project, editorPath, compatible!, plan, stopwatch, stageTimer);

        if (plan.UnityExports != UnityBatchExports.None && unityEditorRunner.ReadEditorStatus(project.RootPath).IsPlaying)
            throw new ApiProblemException(409, "The Editor is playing.", "Stop Play Mode before starting analysis.");
        var createsAssetGraph = plan.UnityExports.HasFlag(UnityBatchExports.AssetGraph);
        using var pendingFiles = UnityGraphFiles.CreatePending(project.RootPath, createsAssetGraph, plan.RunsRoslyn, logger);
        var assetGraphPath = pendingFiles.GetGraphFilePath(GraphFileKind.AssetGraph);
        if (plan.WantsEdges && !File.Exists(assetGraphPath) && !createsAssetGraph)
            throw new ApiProblemException(StatusCodes.Status409Conflict, "The asset graph has not been generated.",
                "Run POST /api/unity/asset-graph or POST /api/unity/analysis before generating edges.");
        if (plan.UnityExports != UnityBatchExports.None)
        {
            EnsureExporterPackageInstalled(project.RootPath, cancellationToken);
            await stageTimer.MeasureAsync("unity", () => unityEditorRunner.RunBatchExportAsync(project.RootPath, editorPath, plan.UnityExports,
                createsAssetGraph || plan.UnityExports.HasFlag(UnityBatchExports.CodeAssetReferences) ? assetGraphPath : null, cancellationToken));
        }
        var assetGraph = createsAssetGraph
            ? new SnapshotGraph<AssetGraphSummary>(fingerprint, SummarizeAssetGraph(assetGraphPath))
            : CopiedGraph(compatible?.AssetGraph, assetGraphPath, summary => summary with { FilePath = assetGraphPath });
        var codeGraphPath = pendingFiles.GetGraphFilePath(GraphFileKind.CodeGraph);
        var codeGraph = CopiedGraph(compatible?.CodeGraph, codeGraphPath, summary => summary with { FilePath = codeGraphPath });
        SnapshotGraph<CodeAssetEdgesSummary>? edges = null;
        if (plan.RunsRoslyn)
        {
            var (codeSummary, edgeSummary) = await ExtractCodeGraphWithOptionalEdgesAsync(
                project.RootPath, pendingFiles, plan.WantsEdges, stageTimer, cancellationToken);
            codeGraph = new SnapshotGraph<CodeGraphSummary>(fingerprint, codeSummary);
            edges = edgeSummary is null ? null : new SnapshotGraph<CodeAssetEdgesSummary>(fingerprint, edgeSummary);
        }
        var snapshot = new GraphSnapshot(pendingFiles.Id,
            publishedDirectory is null ? null : Path.GetFileName(publishedDirectory), DateTimeOffset.UtcNow,
            GraphSnapshots.ToolVersion, project.UnityVersion, git, assetGraph, codeGraph, edges,
            plan.RunsRoslyn ? GraphSnapshots.HashFile(UnityProjectPaths.GetCompilationManifestPath(project.RootPath)) : compatible?.CompilationManifestSha256,
            plan.RunsRoslyn && plan.WantsEdges ? GraphSnapshots.HashFile(UnityProjectPaths.GetCodeAssetReferencesPath(project.RootPath))
                : compatible?.CodeAssetReferencesSha256);
        GraphSnapshots.Write(pendingFiles.DirectoryPath, snapshot);
        pendingFiles.Publish(cancellationToken);
        return CreateResult(project, editorPath, snapshot, plan, stopwatch, stageTimer);
    }

    // A graph copied from the published set keeps the fingerprint that it was created from.
    private static SnapshotGraph<TSummary>? CopiedGraph<TSummary>(SnapshotGraph<TSummary>? published, string copiedPath,
        Func<TSummary, TSummary> moveSummary) =>
        published is null || !File.Exists(copiedPath) ? null : published with { Summary = moveSummary(published.Summary) };

    private static ExtractionResult CreateResult(UnityProject project, string editorPath, GraphSnapshot snapshot, AnalysisPlan plan,
        Stopwatch stopwatch, StageTimer stageTimer) =>
        new(project.RootPath, editorPath,
            plan.WantsAssets ? snapshot.AssetGraph?.Summary : null,
            plan.WantsCode ? snapshot.CodeGraph?.Summary : null,
            plan.WantsEdges ? snapshot.CodeAssetEdges?.Summary : null,
            stopwatch.Elapsed.TotalSeconds, snapshot.Id, plan.ReusedGraphs, stageTimer.Stages);

    // Keeps Roslyn results of unchanged assemblies, mostly packages, between requests for a project.
    private readonly CodeGraphCache codeGraphCache = new();

    private async Task<(CodeGraphSummary CodeGraph, CodeAssetEdgesSummary? Edges)> ExtractCodeGraphWithOptionalEdgesAsync(
        string projectPath, UnityGraphFiles pendingFiles, bool exportsEdges, StageTimer stageTimer, CancellationToken cancellationToken)
    {
        var extractor = new UnityEditorCodeGraphExtractor { Cache = codeGraphCache };
        var (codeGraph, edgeDocument) = exportsEdges
            ? extractor.ExtractCodeGraphWithAssetEdges(projectPath, pendingFiles.GetGraphFilePath(GraphFileKind.AssetGraph), cancellationToken, stageTimer)
            : (extractor.ExtractCodeGraph(projectPath, cancellationToken, stageTimer), (CodeAssetEdgeDocument?)null);
        var codeGraphPath = pendingFiles.GetGraphFilePath(GraphFileKind.CodeGraph);
        var edgePath = pendingFiles.GetGraphFilePath(GraphFileKind.CodeAssetEdges);
        await stageTimer.MeasureAsync("write", async () =>
        {
            await CodeGraphJsonSerializer.WriteCodeGraphToFileAsync(codeGraph, codeGraphPath, cancellationToken);
            if (edgeDocument is not null) await CodeGraphJsonSerializer.WriteCodeAssetEdgesToFileAsync(edgeDocument, edgePath, cancellationToken);
        });
        var codeGraphSummary = new CodeGraphSummary(codeGraphPath, codeGraph.Nodes.Count, codeGraph.Edges.Count, codeGraph.FileEdges.Count);
        return (codeGraphSummary, edgeDocument is null ? null : new CodeAssetEdgesSummary(edgePath, edgeDocument.Edges.Count, edgeDocument.Diagnostics.Count));
    }

    /// <summary>
    /// Decides which work an extraction needs. A graph is current when its fingerprint matches the saved project.
    /// When only C# file contents changed, Roslyn reuses the saved compilation manifest and Unity reference data.
    /// </summary>
    private sealed record AnalysisPlan(bool WantsAssets, bool WantsCode, bool WantsEdges, UnityBatchExports UnityExports, bool RunsRoslyn)
    {
        public bool IsCurrent => UnityExports == UnityBatchExports.None && !RunsRoslyn;

        public IReadOnlyList<GraphFileKind> ReusedGraphs => new[]
        {
            WantsAssets && !UnityExports.HasFlag(UnityBatchExports.AssetGraph) ? GraphFileKind.AssetGraph : (GraphFileKind?)null,
            WantsCode && !RunsRoslyn ? GraphFileKind.CodeGraph : null,
            WantsEdges && !RunsRoslyn ? GraphFileKind.CodeAssetEdges : null
        }.OfType<GraphFileKind>().ToArray();

        public static AnalysisPlan Create(UnityBatchExports exports, GraphSnapshot? reusable, string? publishedDirectory,
            ProjectFingerprint current, string projectRootPath)
        {
            var wantsAssets = exports.HasFlag(UnityBatchExports.AssetGraph);
            var wantsCode = exports.HasFlag(UnityBatchExports.CompilationManifest);
            var wantsEdges = exports.HasFlag(UnityBatchExports.CodeAssetReferences);
            bool IsPublished(GraphFileKind kind) => publishedDirectory is not null
                && File.Exists(UnityGraphFiles.GetGraphFilePath(publishedDirectory, kind));
            // The asset graph does not depend on C# file contents.
            var assetsCurrent = reusable?.AssetGraph?.Fingerprint.Structure == current.Structure && IsPublished(GraphFileKind.AssetGraph);
            var codeCurrent = reusable?.CodeGraph?.Fingerprint == current && IsPublished(GraphFileKind.CodeGraph);
            var edgesCurrent = reusable?.CodeAssetEdges?.Fingerprint == current && IsPublished(GraphFileKind.CodeAssetEdges);
            var runsRoslyn = wantsCode && !(codeCurrent && (!wantsEdges || edgesCurrent));
            // Saved Unity data stays valid while the structure is unchanged and no other tool replaced the file.
            var manifestValid = reusable?.CodeGraph?.Fingerprint.Structure == current.Structure
                && reusable.CompilationManifestSha256 is { } manifestHash
                && manifestHash == GraphSnapshots.HashFile(UnityProjectPaths.GetCompilationManifestPath(projectRootPath));
            var referencesValid = reusable?.CodeAssetEdges?.Fingerprint.Structure == current.Structure
                && reusable.CodeAssetReferencesSha256 is { } referencesHash
                && referencesHash == GraphSnapshots.HashFile(UnityProjectPaths.GetCodeAssetReferencesPath(projectRootPath));
            var unityExports = UnityBatchExports.None;
            if (wantsAssets && !assetsCurrent) unityExports |= UnityBatchExports.AssetGraph;
            if (runsRoslyn && !manifestValid) unityExports |= UnityBatchExports.CompilationManifest;
            // Reference data matches one asset scan. A new scan needs new reference data.
            if (runsRoslyn && wantsEdges && (!referencesValid || unityExports.HasFlag(UnityBatchExports.AssetGraph)))
                unityExports |= UnityBatchExports.CodeAssetReferences;
            return new AnalysisPlan(wantsAssets, wantsCode, wantsEdges, unityExports, runsRoslyn);
        }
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
        var packagePath = GetExporterPackagePath(projectPath);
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

    private static bool IsExporterPackageInstalled(string projectRootPath) =>
        Directory.Exists(GetExporterPackagePath(projectRootPath)) || IsExporterPackageDeclared(projectRootPath);

    private static string GetExporterPackagePath(string projectRootPath) => Path.Combine(projectRootPath, "Packages", ExporterPackageName);

    private static bool IsExporterPackageDeclared(string projectRootPath)
    {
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
