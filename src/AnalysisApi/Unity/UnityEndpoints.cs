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
        GraphSnapshots.GitTimeout = TimeSpan.FromSeconds(Math.Max(1, configuration.GetValue("Unity:GitTimeoutSeconds", 60)));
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
            .ProducesProjectProblems();

        // Cancellation stops owned batch Unity; claimed open-Editor work finishes before cleanup.
        unity.MapPost("/analysis", (UnityProjectRequest request, UnityProjectAnalyzer analyzer, CancellationToken cancellationToken) =>
                RunAsync(() => analyzer.AnalyzeProjectAsync(request, cancellationToken)))
            .WithName("AnalyzeUnityProject")
            .WithSummary("Creates the asset graph, code graph, and code-to-asset edges through a connected or background Unity Editor.")
            .ProducesProjectProblems();

        // Reads no project lock, so it answers while the analysis request runs.
        unity.MapGet("/analysis/progress", Results<Ok<AnalysisProgress>, NoContent, ProblemHttpResult> (string projectPath,
                UnityProjectAnalyzer analyzer) =>
            {
                try { return analyzer.GetProgress(projectPath) is { } progress ? TypedResults.Ok(progress) : TypedResults.NoContent(); }
                catch (Exception exception) when (TryCreateProblem(exception) is { } problem) { return problem; }
            })
            .WithName("GetUnityAnalysisProgress")
            .WithSummary("Reports the running stage and the estimated time left of the project's running analysis. " +
                "Returns 204 when no analysis runs. The estimate uses the last duration of each stage.")
            .ProducesProjectProblems();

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
            .ProducesProjectProblems()
            .ProducesProblem(StatusCodes.Status404NotFound);

        unity.MapGet("/changes", (string projectPath, string source, UnityProjectAnalyzer analyzer, string? snapshotId = null) =>
                Run(() => analyzer.GetGitChanges(projectPath, source, snapshotId)))
            .WithName("GetUnityGitChanges")
            .WithSummary("Lists the files that a git source changed and the matching nodes of one graph set. " +
                "The source is uncommitted, commit:<sha>, or since:<sha>. The snapshot ID selects the graph set. " +
                "The default is the published set. Runs no analysis and does not block one.")
            .ProducesProjectProblems()
            .ProducesProblem(StatusCodes.Status404NotFound);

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
            .ProducesProjectProblems();
        unity.MapDelete("/exporter", (string projectPath, UnityProjectAnalyzer analyzer) =>
                RunWithoutContent(() => analyzer.RemoveExporterPackage(projectPath)))
            .WithName("RemoveUnityExporter")
            .WithSummary("Deletes the exporter folder that the API installed under Packages/. A package that manifest.json declares returns 409.")
            .ProducesProjectProblems()
            .ProducesProblem(StatusCodes.Status404NotFound);
        return endpoints;
    }

    // Every project route can reject the path (400), find the project busy (409), or fail on the project's own data (422).
    private static RouteHandlerBuilder ProducesProjectProblems(this RouteHandlerBuilder route) => route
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
            .ProducesProjectProblems()
            .ProducesProblem(StatusCodes.Status404NotFound);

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
