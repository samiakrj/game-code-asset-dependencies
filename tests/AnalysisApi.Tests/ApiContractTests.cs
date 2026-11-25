using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AnalysisApi.Tests.TestSupport;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AnalysisApi.Tests;

[TestClass]
public sealed class ApiContractTests
{
    [TestMethod]
    public async Task Health_ReportsOk()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();

        Assert.AreEqual("""{"status":"ok"}""", await client.GetStringAsync("/api/health"));
    }

    [TestMethod]
    public async Task SwaggerUi_LoadsTheExistingDocumentAndLocalAssetsWithoutStartingUnity()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var home = await client.GetAsync("/");
        Assert.AreEqual(HttpStatusCode.Redirect, home.StatusCode);
        Assert.AreEqual("/swagger", home.Headers.Location?.OriginalString);

        using var page = await client.GetAsync("/swagger/index.html");
        Assert.AreEqual(HttpStatusCode.OK, page.StatusCode);
        Assert.AreEqual("text/html", page.Content.Headers.ContentType?.MediaType);
        StringAssert.Contains(await page.Content.ReadAsStringAsync(), "swagger-ui");
        var initialization = await client.GetStringAsync("/swagger/index.js");
        StringAssert.Contains(initialization, "/openapi/v1.json");
        foreach (var asset in new[] { "swagger-ui-bundle.js", "swagger-ui-standalone-preset.js", "swagger-ui.css", "index.css" })
        {
            var content = await client.GetByteArrayAsync("/swagger/" + asset);
            Assert.IsGreaterThan(0, content.Length, asset);
        }
        Assert.IsEmpty(api.UnityRunner.Calls);
    }

    [TestMethod]
    public async Task OpenApiDocument_DescribesEveryUnityOperationWithEngineSpecificNames()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();

        using var openApiDocument = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));

        var operationIds = openApiDocument.RootElement.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject().Select(operation => $"{operation.Name.ToUpperInvariant()} {path.Name} {operation.Value.GetProperty("operationId").GetString()}"))
            .Order(StringComparer.Ordinal).ToArray();
        CollectionAssert.AreEqual(new[]
        {
            "DELETE /api/unity/exporter RemoveUnityExporter",
            "DELETE /api/unity/project/data DeleteUnityProjectData",
            "GET /api/health GetHealth",
            "GET /api/unity/asset-graph GetUnityAssetGraph",
            "GET /api/unity/changes GetUnityGitChanges",
            "GET /api/unity/code-asset-edges GetUnityCodeAssetEdges",
            "GET /api/unity/code-graph GetUnityCodeGraph",
            "GET /api/unity/commits ListUnityGitCommits",
            "GET /api/unity/diff GetUnityGraphDiff",
            "GET /api/unity/editors ListUnityEditors",
            "GET /api/unity/project GetUnityProjectInfo",
            "POST /api/unity/analysis AnalyzeUnityProject",
            "POST /api/unity/asset-graph ExtractUnityAssetGraph",
            "POST /api/unity/code-asset-edges ExtractUnityCodeAssetEdges",
            "POST /api/unity/code-graph ExtractUnityCodeGraph",
        }, operationIds);
        var schemas = openApiDocument.RootElement.GetProperty("components").GetProperty("schemas");
        Assert.AreEqual("Game Code Asset Dependencies Analysis API", openApiDocument.RootElement.GetProperty("info").GetProperty("title").GetString());
        Assert.IsTrue(schemas.TryGetProperty("UnityProjectRequest", out _));
        Assert.AreEqual("number", schemas.GetProperty("ExtractionResult").GetProperty("properties").GetProperty("durationSeconds")
            .GetProperty("type").GetString(), "Numbers must not also be documented as strings.");
        Assert.IsTrue(schemas.GetProperty("UnityAsset").GetProperty("properties").TryGetProperty("_guid", out _));
        foreach (var route in new[] { "/api/unity/exporter", "/api/unity/project/data" })
        {
            var responses = openApiDocument.RootElement.GetProperty("paths").GetProperty(route).GetProperty("delete").GetProperty("responses");
            Assert.IsTrue(responses.TryGetProperty("204", out _) && responses.TryGetProperty("409", out _), route);
        }
        foreach (var path in openApiDocument.RootElement.GetProperty("paths").EnumerateObject())
            foreach (var operation in path.Value.EnumerateObject())
                Assert.IsTrue(operation.Value.GetProperty("responses").TryGetProperty("403", out _), path.Name);
    }

    [TestMethod]
    public async Task RejectsRequestsAddressedToAnotherHostName()
    {
        // The API launches local programs, so a web page must not reach it through a rebound DNS name.
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/health");
        request.Headers.Host = "attacker.example";

        var response = await client.SendAsync(request);

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [TestMethod]
    [DataRow("GET", "/api/unity/runtime-capture")]
    [DataRow("POST", "/api/unity/runtime-capture/start")]
    [DataRow("POST", "/api/unity/runtime-capture/stop")]
    public async Task RuntimeCaptureEndpointsAreNotAvailable(string method, string route)
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), route);

        using var response = await client.SendAsync(request);

        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
        Assert.IsEmpty(api.UnityRunner.Calls);
    }

    [TestMethod]
    [DataRow("http://127.0.0.1:5173", true)]
    [DataRow("https://untrusted.example", false)]
    public async Task BrowserGuiPreflight_AllowsOnlyConfiguredOrigins(string origin, bool isAllowed)
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var configuredApi = api.WithWebHostBuilder(builder => builder.UseSetting("Gui:AllowedOrigins:0", "http://127.0.0.1:5173"));
        using var client = configuredApi.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/unity/analysis");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "content-type");
        var response = await client.SendAsync(request);
        Assert.AreEqual(isAllowed ? HttpStatusCode.NoContent : HttpStatusCode.Forbidden, response.StatusCode);
        Assert.AreEqual(isAllowed, response.Headers.Contains("Access-Control-Allow-Origin"));
        if (isAllowed) Assert.AreEqual(origin, response.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    [TestMethod]
    [DataRow("https://untrusted.example", null, null)]
    [DataRow("null", null, null)]
    [DataRow("http://127.0.0.1:5173, https://untrusted.example", null, null)]
    [DataRow("http://127.0.0.1:5173", "http://localhost", null)]
    [DataRow(null, null, "cross-site")]
    public async Task UntrustedSimpleGet_IsRejectedBeforeProjectDiscovery(string? origin, string? secondOrigin, string? fetchSite)
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var configuredApi = api.WithWebHostBuilder(builder => builder.UseSetting("Gui:AllowedOrigins:0", "http://127.0.0.1:5173"));
        using var client = configuredApi.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/unity/project?projectPath=%00");
        if (origin is not null)
            request.Headers.TryAddWithoutValidation("Origin", secondOrigin is null ? new[] { origin } : new[] { origin, secondOrigin });
        if (fetchSite is not null) request.Headers.Add("Sec-Fetch-Site", fetchSite);

        var response = await client.SendAsync(request);

        Assert.AreEqual(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.AreEqual("The request origin is not allowed.",
            (await response.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ProblemDetails>())!.Title);
    }

    [TestMethod]
    [DataRow("http://127.0.0.1:5173", "cross-site")]
    [DataRow("http://localhost", "same-origin")]
    [DataRow(null, null)]
    public async Task ConfiguredSameOriginAndNativeRequests_CanDiscoverProjects(string? origin, string? fetchSite)
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var configuredApi = api.WithWebHostBuilder(builder => builder.UseSetting("Gui:AllowedOrigins:0", "http://127.0.0.1:5173"));
        using var client = configuredApi.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/unity/project?projectPath={Uri.EscapeDataString(project.ProjectPath)}");
        if (origin is not null) request.Headers.Add("Origin", origin);
        if (fetchSite is not null) request.Headers.Add("Sec-Fetch-Site", fetchSite);

        var response = await client.SendAsync(request);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        if (origin == "http://127.0.0.1:5173")
            Assert.AreEqual(origin, response.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }
}
