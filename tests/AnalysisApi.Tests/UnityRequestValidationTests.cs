using System.Net;
using System.Net.Http.Json;
using AnalysisApi.Tests.TestSupport;
using AnalysisApi.Unity;
using Microsoft.AspNetCore.Mvc;

namespace AnalysisApi.Tests;

/// <summary>Invalid requests fail with an explanation before Unity starts, because an Editor launch is slow.</summary>
[TestClass]
public sealed class UnityRequestValidationTests
{
    [TestMethod]
    public async Task RejectsInvalidProjectPathsBeforeStartingUnity()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();

        foreach (var route in new[] { "project", "asset-graph", "code-graph", "code-asset-edges" })
        {
            using var response = await client.GetAsync($"/api/unity/{route}?projectPath=%00");
            Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode, route);
            Assert.AreEqual("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        }
        await PostExpectingProblemAsync(client, "/api/unity/analysis", new UnityProjectRequest("\0"), HttpStatusCode.BadRequest);
        Assert.IsEmpty(api.UnityRunner.Calls);
    }

    [TestMethod]
    [DataRow(@"\\untrusted.invalid\share\Project")]
    [DataRow("//untrusted.invalid/share/Project")]
    [DataRow(@"\/untrusted.invalid/share/Project")]
    [DataRow(@"/\untrusted.invalid/share/Project")]
    [DataRow(@"\\?\UNC\untrusted.invalid\share\Project")]
    [DataRow(@"\\?\C:\Project")]
    public async Task RejectsNetworkAndDeviceProjectPathsBeforeDiscovery(string projectPath)
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();

        foreach (var route in new[] { "project", "asset-graph", "code-graph", "code-asset-edges" })
        {
            using var response = await client.GetAsync($"/api/unity/{route}?projectPath={Uri.EscapeDataString(projectPath)}");
            Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode, route);
            var problem = (await response.Content.ReadFromJsonAsync<ProblemDetails>())!;
            Assert.AreEqual("A local project path is required.", problem.Title, route);
        }
        var postProblem = await PostExpectingProblemAsync(client, "/api/unity/analysis",
            new UnityProjectRequest(projectPath), HttpStatusCode.BadRequest);
        Assert.AreEqual("A local project path is required.", postProblem.Title);
        Assert.IsEmpty(api.UnityRunner.Calls);
    }

    [TestMethod]
    public async Task RejectsAFolderThatIsNotAUnityProject()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();

        var problem = await PostExpectingProblemAsync(client, "/api/unity/analysis",
            new UnityProjectRequest(project.EditorSearchDirectory), HttpStatusCode.BadRequest);

        Assert.AreEqual("The folder is not a Unity project.", problem.Title);
        Assert.IsEmpty(api.UnityRunner.Calls);
    }

    [TestMethod]
    [DataRow("asset-graph")]
    [DataRow("code-graph")]
    [DataRow("analysis")]
    public async Task InstallsTheMissingExporterOnceWithoutChangingTheManifest(string route)
    {
        using var project = new TestUnityProject(installExporterPackage: false);
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();

        var manifestPath = Path.Combine(project.ProjectPath, "Packages", "manifest.json");
        var manifest = await File.ReadAllTextAsync(manifestPath);
        var info = await client.GetFromJsonAsync<UnityProjectInfo>($"/api/unity/project?projectPath={Uri.EscapeDataString(project.ProjectPath)}");
        Assert.IsFalse(info!.IsExporterPackageInstalled);
        var packagePath = Path.Combine(project.ProjectPath, "Packages", UnityProjectAnalyzer.ExporterPackageName);
        Assert.IsFalse(Directory.Exists(packagePath), "Reading project info must not install packages.");
        var request = new UnityProjectRequest(project.ProjectPath);
        using var response = await client.PostAsJsonAsync("/api/unity/" + route, request);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        var sourcePath = Path.Combine(AppContext.BaseDirectory, "UnityExporter");
        foreach (var source in Directory.EnumerateFiles(sourcePath, "*", SearchOption.AllDirectories))
            CollectionAssert.AreEqual(await File.ReadAllBytesAsync(source),
                await File.ReadAllBytesAsync(Path.Combine(packagePath, Path.GetRelativePath(sourcePath, source))));
        Assert.AreEqual(manifest, await File.ReadAllTextAsync(manifestPath));

        var packageJson = Path.Combine(packagePath, "package.json");
        var customizedPackage = await File.ReadAllTextAsync(packageJson) + "\n";
        await File.WriteAllTextAsync(packageJson, customizedPackage);
        using var repeated = await client.PostAsJsonAsync("/api/unity/" + route, request);
        Assert.AreEqual(HttpStatusCode.OK, repeated.StatusCode);
        Assert.AreEqual(customizedPackage, await File.ReadAllTextAsync(packageJson), "Existing packages must not be overwritten.");
    }

    [TestMethod]
    public async Task RequiresTheEditorToCloseBeforeInstallingTheMissingExporter()
    {
        using var project = new TestUnityProject(installExporterPackage: false);
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        Directory.CreateDirectory(Path.Combine(project.ProjectPath, "Temp"));
        using var editorLock = new FileStream(Path.Combine(project.ProjectPath, "Temp", "UnityLockfile"),
            FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        var problem = await PostExpectingProblemAsync(client, "/api/unity/analysis",
            new UnityProjectRequest(project.ProjectPath), HttpStatusCode.Conflict);
        Assert.AreEqual("Close Unity for initial exporter setup.", problem.Title);
        Assert.IsFalse(Directory.Exists(Path.Combine(project.ProjectPath, "Packages", UnityProjectAnalyzer.ExporterPackageName)));
        Assert.IsEmpty(api.UnityRunner.Calls);
    }

    [TestMethod]
    public async Task FailedExporterInstallationPreservesTheDestinationAndCleansStaging()
    {
        using var project = new TestUnityProject(installExporterPackage: false);
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        var packagePath = Path.Combine(project.ProjectPath, "Packages", UnityProjectAnalyzer.ExporterPackageName);
        await File.WriteAllTextAsync(packagePath, "existing file");
        await PostExpectingProblemAsync(client, "/api/unity/analysis",
            new UnityProjectRequest(project.ProjectPath), HttpStatusCode.UnprocessableEntity);
        Assert.AreEqual("existing file", await File.ReadAllTextAsync(packagePath));
        Assert.IsEmpty(Directory.GetDirectories(project.DataDirectory, "exporter-*"));
        Assert.IsEmpty(api.UnityRunner.Calls);
    }

    [TestMethod]
    public async Task RejectsAProjectWhoseEditorVersionIsNotInstalled()
    {
        using var project = new TestUnityProject(installEditor: false);
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();

        var problem = await PostExpectingProblemAsync(client, "/api/unity/code-graph",
            new UnityProjectRequest(project.ProjectPath), HttpStatusCode.BadRequest);

        StringAssert.Contains(problem.Detail, TestUnityProject.UnityVersion);
    }

    [TestMethod]
    public async Task RejectsAMissingExplicitEditorPath()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();

        var problem = await PostExpectingProblemAsync(client, "/api/unity/analysis",
            new UnityProjectRequest(project.ProjectPath, Path.Combine(project.EditorSearchDirectory, "missing.exe")), HttpStatusCode.BadRequest);

        Assert.AreEqual("The Unity Editor was not found.", problem.Title);
    }

    [TestMethod]
    public async Task ReportsUnityFailuresAsUnprocessableWithTheEditorMessage()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        api.UnityRunner.FailureToThrow = new InvalidOperationException("Unity batch export failed (exit code 1).");
        using var client = api.CreateClient();

        var problem = await PostExpectingProblemAsync(client, "/api/unity/analysis",
            new UnityProjectRequest(project.ProjectPath), HttpStatusCode.UnprocessableEntity);

        Assert.AreEqual("Unity batch export failed (exit code 1).", problem.Detail);
        Assert.IsFalse(Directory.Exists(project.DataDirectory) && Directory.EnumerateFiles(project.DataDirectory).Any());
    }

    [TestMethod]
    public async Task RejectsASecondExtractionOfTheSameProjectWhileOneIsRunning()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        var releaseFirstExport = new TaskCompletionSource();
        api.UnityRunner.ExportGate = releaseFirstExport.Task;
        using var client = api.CreateClient();
        var request = new UnityProjectRequest(project.ProjectPath);

        var firstExtraction = client.PostAsJsonAsync("/api/unity/analysis", request);
        while (api.UnityRunner.Calls.Count == 0) await Task.Delay(10);
        try
        {
            using var secondExtraction = await client.PostAsJsonAsync("/api/unity/asset-graph", request);
            Assert.AreEqual(HttpStatusCode.Conflict, secondExtraction.StatusCode);
            foreach (var route in new[] { "project", "asset-graph", "code-graph", "code-asset-edges" })
            {
                using var response = await client.GetAsync($"/api/unity/{route}?projectPath={Uri.EscapeDataString(project.ProjectPath)}");
                Assert.AreEqual(HttpStatusCode.Conflict, response.StatusCode, route);
            }
        }
        finally { releaseFirstExport.SetResult(); }
        Assert.AreEqual(HttpStatusCode.OK, (await firstExtraction).StatusCode);
        Assert.HasCount(1, api.UnityRunner.Calls);
    }

    [TestMethod]
    public async Task DescribesMalformedRequestBodiesAsProblems()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();

        // Unescaped Windows backslashes are a common client mistake.
        var response = await client.PostAsync("/api/unity/analysis",
            new StringContent("""{"projectPath":"C:\Games\Project"}""", System.Text.Encoding.UTF8, "application/json"));

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.AreEqual("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        StringAssert.Contains((await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail, "invalid escapable character");
        Assert.IsEmpty(api.UnityRunner.Calls);
    }

    [TestMethod]
    public async Task ReturnsNotFoundForGraphsThatWereNeverGenerated()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();

        var response = await client.GetAsync($"/api/unity/asset-graph?projectPath={Uri.EscapeDataString(project.ProjectPath)}");

        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
        Assert.AreEqual("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [TestMethod]
    public async Task AnalysisRejectsAnEditorInPlayMode()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        api.UnityRunner.EditorStatus = new UnityEditorStatus(true, true);

        await PostExpectingProblemAsync(client, "/api/unity/analysis", new UnityProjectRequest(project.ProjectPath), HttpStatusCode.Conflict);

        Assert.IsEmpty(api.UnityRunner.Calls);
    }

    private static async Task<ProblemDetails> PostExpectingProblemAsync(HttpClient client, string route,
        UnityProjectRequest request, HttpStatusCode expectedStatusCode)
    {
        var response = await client.PostAsJsonAsync(route, request);
        Assert.AreEqual(expectedStatusCode, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ProblemDetails>())!;
    }
}
