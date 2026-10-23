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
            .WithSummary("Lists Unity Editors installed in Unity Hub's folders and in configured search folders.");

        unity.MapGet("/project", (string projectPath, UnityProjectAnalyzer analyzer) =>
                Run(() => analyzer.GetProjectInfo(projectPath)))
            .WithName("GetUnityProjectInfo")
            .WithSummary("Reports the project's Unity version, the matching installed Editor, the exporter package, and generated graphs.")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        MapExtraction(unity, "/asset-graph", "ExtractUnityAssetGraph",
            "Scans assets and their dependencies through the connected or background Unity Editor.",
            (analyzer, request, cancellationToken) => analyzer.ExtractAssetGraphAsync(request, cancellationToken));
        MapExtraction(unity, "/code-graph", "ExtractUnityCodeGraph",
            "Exports Unity's compilation inputs and extracts C# type and file dependencies.",
            (analyzer, request, cancellationToken) => analyzer.ExtractCodeGraphAsync(request, cancellationToken));
        MapExtraction(unity, "/code-asset-edges", "ExtractUnityCodeAssetEdges",
            "Links the stored asset graph to freshly extracted code; also rewrites the code graph so edge IDs match it.",
            (analyzer, request, cancellationToken) => analyzer.ExtractCodeAssetEdgesAsync(request, cancellationToken));
        MapExtraction(unity, "/analysis", "AnalyzeUnityProject",
            "Generates all three graphs; runtimeCapture optionally adds a bounded Play session before publishing.",
            (analyzer, request, cancellationToken) => analyzer.AnalyzeProjectAsync(request, cancellationToken));

        MapGeneratedFile<UnityAssetGraph>(unity, "/asset-graph", "GetUnityAssetGraph", GraphFileKind.AssetGraph,
            "Returns the stored asset graph in the original Unity scan format.");
        MapGeneratedFile<CodeGraph>(unity, "/code-graph", "GetUnityCodeGraph", GraphFileKind.CodeGraph,
            "Returns the stored code graph.");
        MapGeneratedFile<CodeAssetEdgeDocument>(unity, "/code-asset-edges", "GetUnityCodeAssetEdges", GraphFileKind.CodeAssetEdges,
            "Returns the stored code-to-asset edges and diagnostics.");
        unity.MapGet("/runtime-capture", (string projectPath, UnityProjectAnalyzer analyzer) =>
                Run(() => analyzer.GetEditorStatus(projectPath)))
            .WithName("GetUnityRuntimeCaptureStatus").WithSummary("Reports the connected Editor and runtime capture state.")
            .ProducesProblem(400).ProducesProblem(409);
        unity.MapPost("/runtime-capture/start", (UnityRuntimeCaptureRequest request, UnityProjectAnalyzer analyzer, CancellationToken cancellationToken) =>
                RunAsync(() => analyzer.StartRuntimeCaptureAsync(request, cancellationToken)))
            .WithName("StartUnityRuntimeCapture").WithSummary("Refreshes the graphs and starts a bounded Play Mode capture, reusing an open Editor.")
            .ProducesProblem(400).ProducesProblem(409).ProducesProblem(422);
        unity.MapPost("/runtime-capture/stop", (UnityProjectRequest request, UnityProjectAnalyzer analyzer, CancellationToken cancellationToken) =>
                RunAsync(() => analyzer.StopRuntimeCaptureAsync(request, cancellationToken)))
            .WithName("StopUnityRuntimeCapture").WithSummary("Stops capture, restores the scene setup, and regenerates code and edges with the observed values.")
            .ProducesProblem(400).ProducesProblem(409).ProducesProblem(422);
        return endpoints;
    }

    private static void MapExtraction(RouteGroupBuilder unity, string route, string operationName, string summary,
        Func<UnityProjectAnalyzer, UnityProjectRequest, CancellationToken, Task<ExtractionResult>> extract) =>
        // The request's cancellation token stops Unity when the client disconnects.
        unity.MapPost(route, (UnityProjectRequest request, UnityProjectAnalyzer analyzer, CancellationToken cancellationToken) =>
                RunAsync(() => extract(analyzer, request, cancellationToken)))
            .WithName(operationName)
            .WithSummary(summary)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

    private static void MapGeneratedFile<TDocument>(RouteGroupBuilder unity, string route, string operationName,
        GraphFileKind graphFileKind, string summary) =>
        unity.MapGet(route, (string projectPath, UnityProjectAnalyzer analyzer) =>
                ReturnGeneratedFile(() => analyzer.OpenGeneratedGraph(projectPath, graphFileKind)))
            .WithName(operationName)
            .WithSummary(summary)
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
