using System.Net;
using System.Net.Http.Json;
using AnalysisApi.Shared;
using AnalysisApi.Tests.TestSupport;
using AnalysisApi.Unity;
using CodeGraphExtractor;
using Microsoft.AspNetCore.Mvc;

namespace AnalysisApi.Tests;

/// <summary>Checks the routes that remove the exporter and the saved analysis data from a project.</summary>
[TestClass]
public sealed class UnityProjectCleanupTests
{
    [TestMethod]
    public async Task DeleteProjectData_DeletesTheDataFolderAndThePublishedSet()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        await AnalyzeAsync(client, project);
        Assert.IsTrue(Directory.Exists(project.DataDirectory));

        using var response = await client.DeleteAsync(DataRoute(project));

        Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode, await response.Content.ReadAsStringAsync());
        Assert.IsFalse(Directory.Exists(project.DataDirectory));
        var info = await GetProjectInfoAsync(client, project);
        Assert.IsNull(info.Snapshot);
        Assert.IsNull(info.AssetGraph);
        Assert.AreEqual(ProjectChanges.Full, info.Changes);
        Assert.IsTrue(info.IsExporterPackageInstalled, "Deleting the data must keep the exporter.");
    }

    [TestMethod]
    public async Task DeleteProjectData_SucceedsWhenNoDataExists()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();

        using var response = await client.DeleteAsync(DataRoute(project));

        Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);
    }

    [TestMethod]
    public async Task RemoveExporter_DeletesTheFolderThatTheApiInstalled()
    {
        using var project = new TestUnityProject(installExporterPackage: false);
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        await AnalyzeAsync(client, project);
        var packagePath = Path.Combine(project.ProjectPath, "Packages", UnityProjectAnalyzer.ExporterPackageName);
        Assert.IsTrue(Directory.Exists(packagePath));

        using var response = await client.DeleteAsync(ExporterRoute(project));

        Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode, await response.Content.ReadAsStringAsync());
        Assert.IsFalse(Directory.Exists(packagePath));
        Assert.IsTrue(Directory.Exists(project.DataDirectory), "Removing the exporter must keep the saved data.");
        Assert.IsFalse((await GetProjectInfoAsync(client, project)).IsExporterPackageInstalled);
    }

    [TestMethod]
    public async Task RemovingBoth_MakesTheNextAnalysisInstallTheExporterAndRunUnity()
    {
        using var project = new TestUnityProject(installExporterPackage: false);
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        await AnalyzeAsync(client, project);

        using (var data = await client.DeleteAsync(DataRoute(project))) Assert.AreEqual(HttpStatusCode.NoContent, data.StatusCode);
        using (var exporter = await client.DeleteAsync(ExporterRoute(project))) Assert.AreEqual(HttpStatusCode.NoContent, exporter.StatusCode);
        var info = await GetProjectInfoAsync(client, project);
        Assert.IsFalse(info.IsExporterPackageInstalled);
        Assert.IsNull(info.Snapshot);

        var next = await AnalyzeAsync(client, project);

        Assert.HasCount(2, api.UnityRunner.Calls);
        Assert.AreEqual(UnityBatchExports.All, api.UnityRunner.Calls[1].Exports);
        Assert.IsEmpty(next.ReusedGraphs);
        Assert.IsTrue(Directory.Exists(Path.Combine(project.ProjectPath, "Packages", UnityProjectAnalyzer.ExporterPackageName)));
    }

    [TestMethod]
    public async Task RemoveExporter_RejectsAPackageThatTheManifestDeclares()
    {
        using var project = new TestUnityProject(installExporterPackage: true);
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        var manifestPath = Path.Combine(project.ProjectPath, "Packages", "manifest.json");
        var manifest = await File.ReadAllTextAsync(manifestPath);
        // An embedded copy next to the declaration must stay too: Package Manager owns this package.
        var packagePath = Path.Combine(project.ProjectPath, "Packages", UnityProjectAnalyzer.ExporterPackageName);
        Directory.CreateDirectory(packagePath);

        var problem = await DeleteExpectingProblemAsync(client, ExporterRoute(project), HttpStatusCode.Conflict);

        Assert.AreEqual("The project declares the exporter package.", problem.Title);
        StringAssert.Contains(problem.Detail, "Package Manager");
        Assert.AreEqual(manifest, await File.ReadAllTextAsync(manifestPath));
        Assert.IsTrue(Directory.Exists(packagePath));
    }

    [TestMethod]
    public async Task RemoveExporter_IsNotFoundWithoutAnExporter()
    {
        using var project = new TestUnityProject(installExporterPackage: false);
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();

        var problem = await DeleteExpectingProblemAsync(client, ExporterRoute(project), HttpStatusCode.NotFound);

        Assert.AreEqual("The project has no exporter.", problem.Title);
    }

    [TestMethod]
    public async Task RemoveExporter_RejectsALinkedPackageFolder()
    {
        using var project = new TestUnityProject(installExporterPackage: false);
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        var target = Path.Combine(project.EditorSearchDirectory, "linked-exporter");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "package.json"), "{}");
        var packagePath = Path.Combine(project.ProjectPath, "Packages", UnityProjectAnalyzer.ExporterPackageName);
        try { Directory.CreateSymbolicLink(packagePath, target); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Assert.Inconclusive("This account cannot create symbolic links: " + exception.Message);
        }

        var problem = await DeleteExpectingProblemAsync(client, ExporterRoute(project), HttpStatusCode.Conflict);

        Assert.AreEqual("The exporter folder is a link.", problem.Title);
        Assert.IsTrue(File.Exists(Path.Combine(target, "package.json")), "The link target must stay.");
    }

    [TestMethod]
    public async Task CleanupRoutes_RejectAProjectThatIsBeingAnalyzed()
    {
        using var project = new TestUnityProject(installExporterPackage: false);
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        await AnalyzeAsync(client, project);
        var releaseExport = new TaskCompletionSource();
        api.UnityRunner.ExportGate = releaseExport.Task;
        var analysis = client.PostAsJsonAsync("/api/unity/analysis", new UnityProjectRequest(project.ProjectPath, Rebuild: true));
        while (api.UnityRunner.Calls.Count < 2) await Task.Delay(10);
        try
        {
            foreach (var route in new[] { DataRoute(project), ExporterRoute(project) })
            {
                var problem = await DeleteExpectingProblemAsync(client, route, HttpStatusCode.Conflict);
                Assert.AreEqual("The project is already being analyzed.", problem.Title, route);
            }
        }
        finally { releaseExport.SetResult(); }

        Assert.AreEqual(HttpStatusCode.OK, (await analysis).StatusCode);
        Assert.IsTrue(Directory.Exists(project.DataDirectory));
        Assert.IsTrue(Directory.Exists(Path.Combine(project.ProjectPath, "Packages", UnityProjectAnalyzer.ExporterPackageName)));
    }

    [TestMethod]
    public async Task CleanupRoutes_RejectAnOpenEditor()
    {
        using var project = new TestUnityProject(installExporterPackage: false);
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        await AnalyzeAsync(client, project);
        Directory.CreateDirectory(Path.Combine(project.ProjectPath, "Temp"));
        using var editorLock = new FileStream(Path.Combine(project.ProjectPath, "Temp", "UnityLockfile"),
            FileMode.Create, FileAccess.ReadWrite, FileShare.None);

        foreach (var route in new[] { DataRoute(project), ExporterRoute(project) })
        {
            var problem = await DeleteExpectingProblemAsync(client, route, HttpStatusCode.Conflict);
            Assert.AreEqual("Close Unity before cleanup.", problem.Title, route);
        }

        Assert.IsTrue(Directory.Exists(project.DataDirectory));
        Assert.IsTrue(Directory.Exists(Path.Combine(project.ProjectPath, "Packages", UnityProjectAnalyzer.ExporterPackageName)));
    }

    [TestMethod]
    [DataRow("%00")]
    [DataRow("%2F%2Funtrusted.invalid%2Fshare%2FProject")]
    public async Task CleanupRoutes_RejectInvalidProjectPaths(string projectPath)
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();

        foreach (var route in new[] { "project/data", "exporter" })
            await DeleteExpectingProblemAsync(client, $"/api/unity/{route}?projectPath={projectPath}", HttpStatusCode.BadRequest);
    }

    private static string DataRoute(TestUnityProject project) =>
        $"/api/unity/project/data?projectPath={Uri.EscapeDataString(project.ProjectPath)}";

    private static string ExporterRoute(TestUnityProject project) =>
        $"/api/unity/exporter?projectPath={Uri.EscapeDataString(project.ProjectPath)}";

    private static async Task<ExtractionResult> AnalyzeAsync(HttpClient client, TestUnityProject project)
    {
        using var response = await client.PostAsJsonAsync("/api/unity/analysis", new UnityProjectRequest(project.ProjectPath));
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ExtractionResult>())!;
    }

    private static async Task<UnityProjectInfo> GetProjectInfoAsync(HttpClient client, TestUnityProject project) =>
        (await client.GetFromJsonAsync<UnityProjectInfo>($"/api/unity/project?projectPath={Uri.EscapeDataString(project.ProjectPath)}"))!;

    private static async Task<ProblemDetails> DeleteExpectingProblemAsync(HttpClient client, string route, HttpStatusCode expectedStatusCode)
    {
        using var response = await client.DeleteAsync(route);
        Assert.AreEqual(expectedStatusCode, response.StatusCode, await response.Content.ReadAsStringAsync());
        Assert.AreEqual("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return (await response.Content.ReadFromJsonAsync<ProblemDetails>())!;
    }
}
