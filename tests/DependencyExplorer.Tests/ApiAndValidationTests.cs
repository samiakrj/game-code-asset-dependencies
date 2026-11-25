using System.Net;
using System.Text.Json;
using AnalysisApi.Shared;
using AnalysisApi.Unity;
using DependencyExplorer.Core;

namespace DependencyExplorer.Tests;

[TestClass]
public sealed class ApiAndValidationTests
{
    [TestMethod]
    public async Task Client_UsesExistingPostAndGetContracts()
    {
        var requests = new List<(string Method, string Uri, string Body)>();
        using var handler = new Handler(async (request, token) => {
            requests.Add((request.Method.Method, request.RequestUri!.ToString(), request.Content is null ? "" : await request.Content.ReadAsStringAsync(token)));
            return new(HttpStatusCode.OK) { Content = new StringContent(request.Method == HttpMethod.Post
                ? "{\"projectPath\":\"C:/Game\",\"editorPath\":\"editor\",\"durationSeconds\":1}" : "{}") };
        });
        using var http = new HttpClient(handler) { BaseAddress = new("http://127.0.0.1:5288/") };
        var client = new AnalysisApiClient(http);
        await client.AnalyzeAsync("C:/Game & Test", default);
        await client.GetAssetGraphAsync("C:/Game & Test", default);
        await client.GetCodeGraphAsync("C:/Game & Test", default, "0f0f");
        await client.GetCodeAssetEdgesAsync("C:/Game & Test", default);
        Assert.AreEqual("POST", requests[0].Method);
        StringAssert.EndsWith(requests[0].Uri, "/api/unity/analysis");
        using var body = JsonDocument.Parse(requests[0].Body);
        Assert.AreEqual("C:/Game & Test", body.RootElement.GetProperty("projectPath").GetString());
        StringAssert.Contains(requests[1].Uri, "/api/unity/asset-graph?projectPath=");
        StringAssert.Contains(requests[1].Uri, "%26");
        StringAssert.Contains(requests[2].Uri, "/api/unity/code-graph?projectPath=");
        StringAssert.EndsWith(requests[2].Uri, "&snapshotId=0f0f");
        Assert.DoesNotContain("snapshotId", requests[1].Uri);
        StringAssert.Contains(requests[3].Uri, "/api/unity/code-asset-edges?projectPath=");
        StringAssert.Contains(requests[3].Uri, "%26");
    }

    [TestMethod]
    public async Task Client_GetsGitChangesWithEncodedQuery()
    {
        string? uri = null;
        using var handler = new Handler((request, _) => {
            uri = request.RequestUri!.AbsoluteUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(
                """{"commit":"abc123","snapshotId":"0f0f","paths":["Assets/A.cs","Assets/Gone.txt"],"assetNodes":["guid"],"codeNodes":["T:A"],"unmatchedPaths":["Assets/Gone.txt"]}""") });
        });
        using var http = new HttpClient(handler) { BaseAddress = new("http://127.0.0.1:5288/") };

        var changes = await new AnalysisApiClient(http).GetChangesAsync("C:/Game & Test", "since:abc", default, "0f0f");

        StringAssert.EndsWith(uri, "/api/unity/changes?projectPath=C%3A%2FGame%20%26%20Test&source=since%3Aabc&snapshotId=0f0f");
        Assert.AreEqual("abc123", changes.Commit);
        Assert.AreEqual("0f0f", changes.SnapshotId);
        CollectionAssert.AreEqual(new[] { "guid" }, changes.AssetNodes.ToArray());
        CollectionAssert.AreEqual(new[] { "T:A" }, changes.CodeNodes.ToArray());
        CollectionAssert.AreEqual(new[] { "Assets/Gone.txt" }, changes.UnmatchedPaths.ToArray());
    }

    [TestMethod]
    public async Task Client_GetsCommitHistory()
    {
        string? uri = null;
        using var handler = new Handler((request, _) => {
            uri = request.RequestUri!.AbsoluteUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(
                """[{"sha":"abc123","subject":"Fix player","author":"Sam","date":"2026-11-20T10:00:00+00:00"}]""") });
        });
        using var http = new HttpClient(handler) { BaseAddress = new("http://127.0.0.1:5288/") };

        var commits = await new AnalysisApiClient(http).GetCommitsAsync("C:/Game & Test", default);

        StringAssert.EndsWith(uri, "/api/unity/commits?projectPath=C%3A%2FGame%20%26%20Test");
        Assert.AreEqual("abc123", commits.Single().Sha);
        Assert.AreEqual("Fix player", commits.Single().Subject);
        Assert.AreEqual(new DateTimeOffset(2026, 11, 20, 10, 0, 0, TimeSpan.Zero), commits.Single().Date);
    }

    [TestMethod]
    public async Task ApiProblem_IsVisibleToUser()
    {
        using var handler = new Handler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Conflict) {
            Content = new StringContent("{\"detail\":\"Save unsaved Unity scenes first.\"}") }));
        using var http = new HttpClient(handler) { BaseAddress = new("http://localhost/") };
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => new AnalysisApiClient(http).AnalyzeAsync("project", default));
        StringAssert.Contains(error.Message, "Save unsaved Unity scenes first.");
    }

    [TestMethod]
    public async Task GraphDiff_ParsesTheComparison()
    {
        string? uri = null;
        using var handler = new Handler((request, _) =>
        {
            uri = request.RequestUri!.PathAndQuery;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""
                {"kind":"CodeGraph","fromSnapshotId":"a","toSnapshotId":"b","addedNodes":["T:Added"],"removedNodes":["T:Removed"],
                 "addedEdges":[{"source":"T:Added","target":"T:Other","relationship":"Uses"}],"removedEdges":[]}
                """) });
        });
        using var http = new HttpClient(handler) { BaseAddress = new("http://127.0.0.1:5288/") };

        var diff = await new AnalysisApiClient(http).GetGraphDiffAsync("C:/Game & Test", GraphFileKind.CodeGraph, default);

        Assert.AreEqual("/api/unity/diff?projectPath=C%3A%2FGame%20%26%20Test&kind=CodeGraph", uri);
        Assert.IsNotNull(diff);
        Assert.AreEqual(GraphFileKind.CodeGraph, diff.Kind);
        Assert.AreEqual("a", diff.FromSnapshotId);
        Assert.AreEqual("b", diff.ToSnapshotId);
        CollectionAssert.AreEqual(new[] { "T:Added" }, diff.AddedNodes.ToArray());
        CollectionAssert.AreEqual(new[] { "T:Removed" }, diff.RemovedNodes.ToArray());
        Assert.AreEqual(new GraphDiffEdge("T:Added", "T:Other", "Uses"), diff.AddedEdges.Single());
        Assert.IsEmpty(diff.RemovedEdges);
    }

    [TestMethod]
    public async Task GraphDiff_IsNullWithoutAReplacedGraphSet()
    {
        using var handler = new Handler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) {
            Content = new StringContent("{\"title\":\"No earlier graph set exists.\"}") }));
        using var http = new HttpClient(handler) { BaseAddress = new("http://localhost/") };

        Assert.IsNull(await new AnalysisApiClient(http).GetGraphDiffAsync("project", GraphFileKind.AssetGraph, default));
    }

    [TestMethod]
    public async Task GraphDiff_ReportsOtherErrors()
    {
        using var handler = new Handler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Conflict) {
            Content = new StringContent("{\"detail\":\"Wait for the running extraction to finish.\"}") }));
        using var http = new HttpClient(handler) { BaseAddress = new("http://localhost/") };

        var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
            new AnalysisApiClient(http).GetGraphDiffAsync("project", GraphFileKind.CodeGraph, default));
        Assert.AreEqual(HttpStatusCode.Conflict, error.StatusCode);
        StringAssert.Contains(error.Message, "Wait for the running extraction to finish.");
    }

    [TestMethod]
    public async Task Cleanup_UsesTheDeleteRoutes()
    {
        var requests = new List<(HttpMethod Method, string Uri)>();
        var exporterStatus = HttpStatusCode.NoContent;
        using var handler = new Handler((request, _) =>
        {
            requests.Add((request.Method, request.RequestUri!.PathAndQuery));
            var status = request.RequestUri!.AbsolutePath.EndsWith("/exporter", StringComparison.Ordinal) ? exporterStatus : HttpStatusCode.NoContent;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent("{\"detail\":\"Close Unity before cleanup.\"}") });
        });
        using var http = new HttpClient(handler) { BaseAddress = new("http://127.0.0.1:5288/") };
        var client = new AnalysisApiClient(http);

        await client.DeleteProjectDataAsync("C:/Game & Test", default);
        Assert.IsTrue(await client.RemoveExporterAsync("C:/Game & Test", default));
        exporterStatus = HttpStatusCode.NotFound;
        Assert.IsFalse(await client.RemoveExporterAsync("C:/Game & Test", default));
        exporterStatus = HttpStatusCode.Conflict;
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => client.RemoveExporterAsync("C:/Game & Test", default));

        StringAssert.Contains(error.Message, "Close Unity before cleanup.");
        Assert.IsTrue(requests.All(request => request.Method == HttpMethod.Delete));
        Assert.AreEqual("/api/unity/project/data?projectPath=C%3A%2FGame%20%26%20Test", requests[0].Uri);
        Assert.AreEqual("/api/unity/exporter?projectPath=C%3A%2FGame%20%26%20Test", requests[1].Uri);
    }

    [TestMethod]
    public void Validation_RequiresAllUnityFolders()
    {
        var root = Path.Combine(Path.GetTempPath(), "DependencyExplorerTests", Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "Assets"));
            var error = Assert.Throws<ArgumentException>(() => UnityProjectValidator.Validate(root));
            StringAssert.Contains(error.Message, "Packages");
            Directory.CreateDirectory(Path.Combine(root, "Packages"));
            Directory.CreateDirectory(Path.Combine(root, "ProjectSettings"));
            Assert.AreEqual(Path.GetFullPath(root), UnityProjectValidator.Validate(root));
            Assert.Throws<ArgumentException>(() => UnityProjectValidator.Validate("\\\\server\\project"));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => respond(request, cancellationToken);
    }
}

