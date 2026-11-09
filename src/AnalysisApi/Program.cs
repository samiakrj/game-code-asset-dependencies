using System.Text.Json.Serialization;
using AnalysisApi.Shared;
using AnalysisApi.Unity;
using Microsoft.AspNetCore.Cors.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddOpenApi(options => options.AddDocumentTransformer((document, _, _) =>
{
    document.Info.Title = "Game Code Asset Dependencies Analysis API";
    document.Info.Description = "Runs the asset-graph, code-graph, and code-to-asset edge extractors for local game projects. "
        + "Each engine has its own route group, such as /api/unity.";
    return Task.CompletedTask;
}));
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
{
    // Explain malformed requests, such as unescaped backslashes in JSON paths, instead of returning a bare 400.
    if (context.Exception is BadHttpRequestException badRequest)
        context.ProblemDetails.Detail = badRequest.InnerException?.Message ?? badRequest.Message;
});
// Report malformed requests the same way in every environment, through the exception handler below.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
// Numbers are numbers, so the OpenAPI schema does not also allow strings. Absent values are written as null,
// matching the schema's required-but-nullable properties.
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict);
var guiCorsPolicy = new CorsPolicyBuilder()
    .WithOrigins(builder.Configuration.GetSection("Gui:AllowedOrigins").Get<string[]>() ?? [])
    .WithMethods("GET", "POST").WithHeaders("Content-Type").Build();
builder.Services.AddCors(options => options.AddDefaultPolicy(guiCorsPolicy));
builder.Services.AddSingleton<ProjectAnalysisLocks>();
builder.Services.AddUnityAnalysis(builder.Configuration);

var app = builder.Build();
app.UseExceptionHandler(new ExceptionHandlerOptions
{
    StatusCodeSelector = exception => exception is BadHttpRequestException badRequest
        ? badRequest.StatusCode : StatusCodes.Status500InternalServerError
});
// Other responses without a body, such as an unknown route, also return problem details.
app.UseStatusCodePages();
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api"))
    {
        var hasOrigin = context.Request.Headers.TryGetValue("Origin", out var origins);
        var origin = origins.Count == 1 ? origins[0] : null;
        var sameOrigin = string.Equals(origin, $"{context.Request.Scheme}://{context.Request.Host}", StringComparison.OrdinalIgnoreCase);
        var disallowedOrigin = hasOrigin && (string.IsNullOrEmpty(origin) || origin == "null" || (!sameOrigin && !guiCorsPolicy.IsOriginAllowed(origin)));
        var crossSiteWithoutOrigin = !hasOrigin && context.Request.Headers["Sec-Fetch-Site"] == "cross-site";
        if (disallowedOrigin || crossSiteWithoutOrigin)
        {
            await Results.Problem("Use this API's origin or a configured GUI origin.", statusCode: StatusCodes.Status403Forbidden,
                title: "The request origin is not allowed.").ExecuteAsync(context);
            return;
        }
    }
    await next(context);
});
app.UseCors();
app.MapOpenApi();
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/openapi/v1.json", "Analysis API v1");
    options.DocumentTitle = "Game Code Asset Dependencies API";
    options.DisplayRequestDuration();
});
app.MapGet("/", () => TypedResults.Redirect("/swagger")).ExcludeFromDescription();
app.MapGet("/api/health", () => new HealthStatus("ok"))
    .ProducesProblem(StatusCodes.Status403Forbidden)
    .WithName("GetHealth").WithSummary("Reports that the Analysis API is running.").WithTags("Health");
app.MapUnityEndpoints();
app.Run();

/// <summary>Entry point; public so integration tests can host the API in memory.</summary>
public partial class Program;
