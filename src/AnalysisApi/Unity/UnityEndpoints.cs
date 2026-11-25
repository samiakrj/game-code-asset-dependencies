using System.Text.Json;
using AnalysisApi.Shared;
using CodeGraphExtractor;
using Microsoft.AspNetCore.Http.HttpResults;

namespace AnalysisApi.Unity;

/// <summary>
/// Unity routes use stable operation IDs for generated clients.
/// </summary>
public static class UnityEndpoints
{
    public static IServiceCollection AddUnityAnalysis(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<UnityAnalysisOptions>(configuration.GetSection("Unity"));
        services.AddSingleton<UnityEditorLocator>();
        services.AddSingleton<UnityEditorCommandClient>();
        services.AddSingleton<IUnityEditorRunner, UnityEditorRunner>();
        services.AddSingleton<UnityProjectAnalyzer>();
        return services;
    }

    public static IEndpointRouteBuilder MapUnityEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var unity = endpoints.MapGroup("/api/unity").WithTags("Unity")
            .ProducesProblem(StatusCodes.Status403Forbidden);

        unity.MapGet("/editors", (UnityEditorLocator editorLocator) => TypedResults.Ok(editorLocator.FindInstalledEditors()))
            .WithName("ListUnityEditors")
            .WithSummary("Lists installed Unity Editors from Unity Hub and the configured search folders.");

        unity.MapGet("/project", (string projectPath, UnityProjectAnalyzer analyzer) =>
                Run(() => analyzer.GetProjectInfo(projectPath)))
            .WithName("GetUnityProjectInfo")
            .WithSummary("Reports the Unity version, matching Editor, exporter package, and generated graphs.")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        MapExtraction(unity, "/asset-graph", "ExtractUnityAssetGraph",
            "Scans assets and dependencies through a connected or background Unity Editor.",
            (analyzer, request, cancellationToken) => analyzer.ExtractAssetGraphAsync(request, cancellationToken));
        MapExtraction(unity, "/code-graph", "ExtractUnityCodeGraph",
            "Exports Unity compilation inputs and extracts C# type and file dependencies.",
            (analyzer, request, cancellationToken) => analyzer.ExtractCodeGraphAsync(request, cancellationToken));
        MapExtraction(unity, "/code-asset-edges", "ExtractUnityCodeAssetEdges",
            "Creates a code graph and code-to-asset edges from the stored asset graph. Both outputs use matching code IDs.",
            (analyzer, request, cancellationToken) => analyzer.ExtractCodeAssetEdgesAsync(request, cancellationToken));
        MapExtraction(unity, "/analysis", "AnalyzeUnityProject",
            "Creates the asset graph, code graph, and code-to-asset edges.",
            (analyzer, request, cancellationToken) => analyzer.AnalyzeProjectAsync(request, cancellationToken));

        MapGeneratedFile<UnityAssetGraph>(unity, "/asset-graph", "GetUnityAssetGraph", GraphFileKind.AssetGraph,
            "Returns the stored asset graph in the Unity scan format.");
        MapGeneratedFile<CodeGraph>(unity, "/code-graph", "GetUnityCodeGraph", GraphFileKind.CodeGraph,
            "Returns the stored code graph.");
        MapGeneratedFile<CodeAssetEdgeDocument>(unity, "/code-asset-edges", "GetUnityCodeAssetEdges", GraphFileKind.CodeAssetEdges,
            "Returns the stored code-to-asset edges and diagnostics.");

        unity.MapGet("/diff", (string projectPath, GraphFileKind kind, UnityProjectAnalyzer analyzer) =>
                Run(() => analyzer.GetGraphDiff(projectPath, kind)))
            .WithName("GetUnityGraphDiff")
            .WithSummary("Lists the nodes and edges that the current graph added or removed compared with the graph set it replaced.")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        unity.MapGet("/changes", (string projectPath, string source, UnityProjectAnalyzer analyzer, string? snapshotId = null) =>
                Run(() => analyzer.GetGitChanges(projectPath, source, snapshotId)))
            .WithName("GetUnityGitChanges")
            .WithSummary("Lists the files that a git source changed and the matching nodes of one graph set. " +
                "The source is uncommitted, commit:<sha>, or since:<sha>. The snapshot ID selects the graph set. " +
                "The default is the published set. Runs no analysis and does not block one.")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        unity.MapGet("/commits", (string projectPath, UnityProjectAnalyzer analyzer) =>
                Run(() => analyzer.GetGitCommits(projectPath)))
            .WithName("ListUnityGitCommits")
            .WithSummary("Lists the newest 100 commits that changed files in the project folder, newest first.")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        unity.MapDelete("/project/data", (string projectPath, UnityProjectAnalyzer analyzer) =>
                RunWithoutContent(() => analyzer.DeleteProjectData(projectPath)))
            .WithName("DeleteUnityProjectData")
            .WithSummary("Deletes Library/CodeGraphExtractor/ with the saved graphs, snapshots, and Editor bridge files, and the cached Roslyn results.")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        unity.MapDelete("/exporter", (string projectPath, UnityProjectAnalyzer analyzer) =>
                RunWithoutContent(() => analyzer.RemoveExporterPackage(projectPath)))
            .WithName("RemoveUnityExporter")
            .WithSummary("Deletes the exporter folder that the API installed under Packages/. A package that manifest.json declares returns 409.")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        return endpoints;
    }

    private static void MapExtraction(RouteGroupBuilder unity, string route, string operationName, string summary,
        Func<UnityProjectAnalyzer, UnityProjectRequest, CancellationToken, Task<ExtractionResult>> extract) =>
        // Cancellation stops owned batch Unity; claimed open-Editor work finishes before cleanup.
        unity.MapPost(route, (UnityProjectRequest request, UnityProjectAnalyzer analyzer, CancellationToken cancellationToken) =>
                RunAsync(() => extract(analyzer, request, cancellationToken)))
            .WithName(operationName)
            .WithSummary(summary)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

    private static void MapGeneratedFile<TDocument>(RouteGroupBuilder unity, string route, string operationName,
        GraphFileKind graphFileKind, string summary) =>
        unity.MapGet(route, (string projectPath, UnityProjectAnalyzer analyzer, string? snapshotId = null) =>
                ReturnGeneratedFile(() => analyzer.OpenGeneratedGraph(projectPath, graphFileKind, snapshotId)))
            .WithName(operationName)
            .WithSummary(summary + " The snapshot ID selects the graph set. The default is the published set.")
            .Produces<TDocument>(StatusCodes.Status200OK, "application/json")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

    // Files are returned byte-for-byte, so IDs and formats are exactly those the extractors wrote.
    private static Results<FileStreamHttpResult, ProblemHttpResult> ReturnGeneratedFile(Func<FileStream> openGeneratedGraph)
    {
        try { return TypedResults.Stream(openGeneratedGraph(), "application/json"); }
        catch (Exception exception) when (TryCreateProblem(exception) is { } problem) { return problem; }
    }

    private static Results<Ok<T>, ProblemHttpResult> Run<T>(Func<T> operation)
    {
        try { return TypedResults.Ok(operation()); }
        catch (Exception exception) when (TryCreateProblem(exception) is { } problem) { return problem; }
    }

    private static Results<NoContent, ProblemHttpResult> RunWithoutContent(Action operation)
    {
        try { operation(); return TypedResults.NoContent(); }
        catch (Exception exception) when (TryCreateProblem(exception) is { } problem) { return problem; }
    }

    private static async Task<Results<Ok<T>, ProblemHttpResult>> RunAsync<T>(Func<Task<T>> operation)
    {
        try { return TypedResults.Ok(await operation()); }
        catch (Exception exception) when (TryCreateProblem(exception) is { } problem) { return problem; }
    }

    // Validation problems keep their status. Failures caused by the project itself (compile errors, Unity export
    // errors, stale data) become 422 with the extractor's message. Anything else is a server error.
    private static ProblemHttpResult? TryCreateProblem(Exception exception) => exception switch
    {
        ApiProblemException problem => CreateProblem(problem),
        InvalidOperationException or InvalidDataException or IOException or JsonException or UnauthorizedAccessException =>
            TypedResults.Problem(exception.Message, statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "The Unity project could not be analyzed."),
        _ => null
    };

    private static ProblemHttpResult CreateProblem(ApiProblemException problem) =>
        TypedResults.Problem(problem.Message, statusCode: problem.StatusCode, title: problem.Title);
}
