using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using AnalysisApi.Shared;
using AnalysisApi.Tests.TestSupport;
using AnalysisApi.Unity;
using CodeGraphExtractor;

namespace AnalysisApi.Tests;

/// <summary>
/// The git repository is the parent folder of the Unity project, so each test also covers a project in a subfolder.
/// </summary>
[TestClass]
public sealed class UnityGitChangesTests
{
    private const string ConsumerId = "UnityAssembly:Assembly-CSharp::T:Consumer";
    private const string DependencyId = "UnityAssembly:Assembly-CSharp::T:Dependency";

    [TestMethod]
    public async Task Uncommitted_ListsChangedAndUntrackedProjectFiles()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        await AnalyzeAndCommitAsync(client, project);
        File.AppendAllText(Path.Combine(project.ProjectPath, "Assets", "Consumer.cs"), " ");
        File.WriteAllText(Path.Combine(project.ProjectPath, "Assets", "Player.prefab.meta"), "guid: 1");
        Directory.CreateDirectory(Path.Combine(project.ProjectPath, "Assets", "New"));
        File.WriteAllText(Path.Combine(project.ProjectPath, "Assets", "New", "Notes.txt"), "new");
        File.WriteAllText(Path.Combine(RepositoryPath(project), "Outside.txt"), "not in the project");
        Directory.CreateDirectory(Path.Combine(project.ProjectPath, "Temp"));
        File.WriteAllText(Path.Combine(project.ProjectPath, "Temp", "Build.txt"), "not in a graph folder");

        var changes = await GetChangesAsync(client, project, "uncommitted");

        CollectionAssert.AreEqual(new[] { "Assets/Consumer.cs", "Assets/New/Notes.txt", "Assets/Player.prefab.meta" }, changes.Paths.ToArray());
        CollectionAssert.AreEqual(new[] { FakeUnityEditorRunner.PrefabGuid }, changes.AssetNodes.ToArray());
        CollectionAssert.AreEqual(new[] { ConsumerId }, changes.CodeNodes.ToArray());
        CollectionAssert.AreEqual(new[] { "Assets/New/Notes.txt" }, changes.UnmatchedPaths.ToArray());
        Assert.AreEqual(Git(project, "rev-parse", "HEAD").Trim(), changes.Commit);
    }

    [TestMethod]
    public async Task CommitAndSince_ListTheFilesOfTheCommitsAndTheUncommittedWork()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        var first = await AnalyzeAndCommitAsync(client, project);
        File.Delete(Path.Combine(project.ProjectPath, "Assets", "Dependency.cs"));
        File.WriteAllText(Path.Combine(project.ProjectPath, "Assets", "Removed.cs"), "public class Removed { }");
        File.WriteAllText(Path.Combine(RepositoryPath(project), "Outside.txt"), "not in the project");
        Git(project, "add", "-A");
        Git(project, "commit", "-m", "second");
        var second = Git(project, "rev-parse", "HEAD").Trim();
        File.AppendAllText(Path.Combine(project.ProjectPath, "Assets", "Consumer.cs"), " ");
        File.WriteAllText(Path.Combine(project.ProjectPath, "Assets", "Untracked.txt"), "new");

        var commit = await GetChangesAsync(client, project, "commit:" + second[..10]);
        var since = await GetChangesAsync(client, project, "since:" + first);

        Assert.AreEqual(second, commit.Commit);
        CollectionAssert.AreEqual(new[] { "Assets/Dependency.cs", "Assets/Removed.cs" }, commit.Paths.ToArray());
        // The current graph still has the deleted file's type. Removed.cs is not in the graph.
        CollectionAssert.AreEqual(new[] { DependencyId }, commit.CodeNodes.ToArray());
        CollectionAssert.AreEqual(new[] { "Assets/Removed.cs" }, commit.UnmatchedPaths.ToArray());
        Assert.AreEqual(first, since.Commit);
        CollectionAssert.AreEqual(new[] { "Assets/Consumer.cs", "Assets/Dependency.cs", "Assets/Removed.cs", "Assets/Untracked.txt" },
            since.Paths.ToArray());
        CollectionAssert.AreEqual(new[] { ConsumerId, DependencyId }, since.CodeNodes.ToArray());
    }

    [TestMethod]
    public async Task Commits_ListOnlyCommitsThatChangedTheProjectFolderNewestFirst()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        var first = await AnalyzeAndCommitAsync(client, project);
        File.AppendAllText(Path.Combine(project.ProjectPath, "Assets", "Consumer.cs"), " ");
        Git(project, "commit", "-am", "Edit consumer");
        var second = Git(project, "rev-parse", "HEAD").Trim();
        File.WriteAllText(Path.Combine(RepositoryPath(project), "Outside.txt"), "not in the project");
        Git(project, "add", "-A");
        Git(project, "commit", "-m", "Outside only");

        var commits = (await client.GetFromJsonAsync<GitCommit[]>(
            $"/api/unity/commits?projectPath={Uri.EscapeDataString(project.ProjectPath)}"))!;

        CollectionAssert.AreEqual(new[] { second, first }, commits.Select(commit => commit.Sha).ToArray());
        Assert.AreEqual("Edit consumer", commits[0].Subject);
        Assert.AreEqual("Test", commits[0].Author);
    }

    [TestMethod]
    public async Task Uncommitted_WithoutACommit_ListsStagedAndUntrackedFiles()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        using (var response = await client.PostAsJsonAsync("/api/unity/analysis", new UnityProjectRequest(project.ProjectPath)))
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        File.WriteAllText(Path.Combine(RepositoryPath(project), ".gitignore"), "Library/\n");
        Git(project, "init", "--quiet");
        Git(project, "add", "Game/Assets/Consumer.cs");

        var changes = await GetChangesAsync(client, project, "uncommitted");

        Assert.IsNull(changes.Commit);
        CollectionAssert.IsSubsetOf(new[] { "Assets/Consumer.cs", "Assets/Dependency.cs" }, changes.Paths.ToArray());
        CollectionAssert.IsSubsetOf(new[] { ConsumerId, DependencyId }, changes.CodeNodes.ToArray());
    }

    [TestMethod]
    public async Task SinceAnotherBranch_ListsOnlyTheChangesAfterTheBranchPoint()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        await AnalyzeAndCommitAsync(client, project);
        Git(project, "checkout", "-q", "-b", "other");
        File.AppendAllText(Path.Combine(project.ProjectPath, "Assets", "Dependency.cs"), " ");
        Git(project, "commit", "-qam", "other branch");
        var other = Git(project, "rev-parse", "HEAD").Trim();
        Git(project, "checkout", "-q", "-");
        File.AppendAllText(Path.Combine(project.ProjectPath, "Assets", "Consumer.cs"), " ");
        Git(project, "commit", "-qam", "this branch");

        var changes = await GetChangesAsync(client, project, "since:other");

        Assert.AreEqual(other, changes.Commit);
        CollectionAssert.AreEqual(new[] { "Assets/Consumer.cs" }, changes.Paths.ToArray());
    }

    [TestMethod]
    public async Task Uncommitted_ListsAStagedEditWhoseWorkTreeFileIsCommittedAgain()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        await AnalyzeAndCommitAsync(client, project);
        var consumer = Path.Combine(project.ProjectPath, "Assets", "Consumer.cs");
        var committed = File.ReadAllBytes(consumer);
        File.AppendAllText(consumer, " ");
        Git(project, "add", "Game/Assets/Consumer.cs");
        File.WriteAllBytes(consumer, committed);

        var changes = await GetChangesAsync(client, project, "uncommitted");

        StringAssert.StartsWith(Git(project, "status", "--porcelain", "--", "Game/Assets/Consumer.cs"), "MM");
        CollectionAssert.AreEqual(new[] { "Assets/Consumer.cs" }, changes.Paths.ToArray());
        CollectionAssert.AreEqual(new[] { ConsumerId }, changes.CodeNodes.ToArray());
    }

    [TestMethod]
    public async Task EmbeddedPackage_MatchesTheAssetPathWithThePackageName()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        await AnalyzeAndCommitAsync(client, project);
        // Unity gives the folder Packages/SharedTools the asset path Packages/com.studio.tools.
        File.WriteAllText(UnityProjectPaths.GetCompilationManifestPath(project.ProjectPath),
            """{"packages":[{"assetPath":"Packages/com.studio.tools","resolvedPath":"Packages/SharedTools"}]}""");
        var dataDirectory = UnityProjectPaths.GetDataDirectory(project.ProjectPath);
        var assetGraphPath = Path.Combine(dataDirectory, "graphs", File.ReadAllText(Path.Combine(dataDirectory, "current-graphs.txt")).Trim(),
            "asset-graph.json");
        var graph = JsonNode.Parse(File.ReadAllText(assetGraphPath))!;
        graph["items"]!.AsArray().Add(new JsonObject { ["_guid"] = "tool", ["_path"] = "Packages/com.studio.tools/Prefabs/Tool.prefab" });
        File.WriteAllText(assetGraphPath, graph.ToJsonString());
        Directory.CreateDirectory(Path.Combine(project.ProjectPath, "Packages", "SharedTools", "Prefabs"));
        File.WriteAllText(Path.Combine(project.ProjectPath, "Packages", "SharedTools", "Prefabs", "Tool.prefab"), "prefab");
        File.WriteAllText(Path.Combine(project.ProjectPath, "Packages", "SharedTools", "Prefabs", "Tool.prefab.meta"), "guid: tool");

        var changes = await GetChangesAsync(client, project, "uncommitted");

        CollectionAssert.AreEqual(new[] { "tool" }, changes.AssetNodes.ToArray());
        CollectionAssert.AreEqual(new[] { "Packages/SharedTools/Prefabs/Tool.prefab", "Packages/SharedTools/Prefabs/Tool.prefab.meta" },
            changes.Paths.ToArray());
        Assert.HasCount(0, changes.UnmatchedPaths);
    }

    [TestMethod]
    [DataRow("true", true)]
    [DataRow("false", false)]
    public async Task CaseOnlyRename_MatchesTheNodeWhenGitIgnoresCase(string ignoreCase, bool matches)
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        await AnalyzeAndCommitAsync(client, project);
        Git(project, "config", "core.ignorecase", ignoreCase);
        // After a rename of Consumer.cs to consumer.cs, a new analysis gives the new capitals. Git keeps the old ones.
        var dataDirectory = UnityProjectPaths.GetDataDirectory(project.ProjectPath);
        var codeGraphPath = Path.Combine(dataDirectory, "graphs", File.ReadAllText(Path.Combine(dataDirectory, "current-graphs.txt")).Trim(),
            "code-graph.json");
        File.WriteAllText(codeGraphPath, File.ReadAllText(codeGraphPath).Replace("Assets/Consumer.cs", "Assets/consumer.cs"));
        File.AppendAllText(Path.Combine(project.ProjectPath, "Assets", "Consumer.cs"), " ");

        var changes = await GetChangesAsync(client, project, "uncommitted");

        CollectionAssert.AreEqual(new[] { "Assets/Consumer.cs" }, changes.Paths.ToArray());
        CollectionAssert.AreEqual(matches ? new[] { ConsumerId } : [], changes.CodeNodes.ToArray());
    }

    [TestMethod]
    public async Task GitFailure_ReportsTheGitError()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        await AnalyzeAndCommitAsync(client, project);
        File.WriteAllText(Path.Combine(RepositoryPath(project), ".git", "index"), "not an index");

        using var response = await client.GetAsync(ChangesUri(project, "uncommitted"));
        var body = await response.Content.ReadAsStringAsync();

        Assert.AreEqual(HttpStatusCode.UnprocessableEntity, response.StatusCode, body);
        StringAssert.Contains(body, "index file");
    }

    [TestMethod]
    public async Task Rename_ListsTheOldAndTheNewPath()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        var first = await AnalyzeAndCommitAsync(client, project);
        Git(project, "mv", "Game/Assets/Dependency.cs", "Game/Assets/Moved.cs");
        Git(project, "commit", "-m", "rename");

        var commit = await GetChangesAsync(client, project, "commit:HEAD");
        var since = await GetChangesAsync(client, project, "since:" + first);

        foreach (var changes in new[] { commit, since })
        {
            CollectionAssert.AreEqual(new[] { "Assets/Dependency.cs", "Assets/Moved.cs" }, changes.Paths.ToArray());
            CollectionAssert.AreEqual(new[] { DependencyId }, changes.CodeNodes.ToArray());
        }
    }

    [TestMethod]
    public async Task Changes_DoNotWaitForTheProjectLock()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        await AnalyzeAndCommitAsync(client, project);
        using var analysisLock = api.Services.GetRequiredService<ProjectAnalysisLocks>().TryAcquire(project.ProjectPath);
        Assert.IsNotNull(analysisLock);

        await GetChangesAsync(client, project, "uncommitted");
    }

    [TestMethod]
    public async Task SnapshotId_MatchesTheRequestedGraphSet()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        await AnalyzeAndCommitAsync(client, project);
        var published = (await GetChangesAsync(client, project, "uncommitted")).SnapshotId;
        Assert.IsNotNull(published);
        using (var response = await client.PostAsJsonAsync("/api/unity/analysis", new UnityProjectRequest(project.ProjectPath, Rebuild: true)))
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());

        var replaced = await GetChangesAsync(client, project, "uncommitted", published);
        using var invalid = await client.GetAsync(ChangesUri(project, "uncommitted") + "&snapshotId=..%2Fgraphs");
        using var unknown = await client.GetAsync(ChangesUri(project, "uncommitted") + "&snapshotId=" + Guid.NewGuid().ToString("N"));

        Assert.AreEqual(published, replaced.SnapshotId);
        Assert.AreNotEqual(published, (await GetChangesAsync(client, project, "uncommitted")).SnapshotId);
        Assert.AreEqual(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.AreEqual(HttpStatusCode.Conflict, unknown.StatusCode);
    }

    [TestMethod]
    public async Task GraphDownload_ReturnsTheGraphOfTheRequestedSet()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        await AnalyzeAndCommitAsync(client, project);
        var replaced = (await GetChangesAsync(client, project, "uncommitted")).SnapshotId!;
        using (var response = await client.PostAsJsonAsync("/api/unity/analysis", new UnityProjectRequest(project.ProjectPath, Rebuild: true)))
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        // Mark the replaced set, so the test can tell the two sets apart.
        var replacedGraph = Path.Combine(SetDirectory(project, replaced), "asset-graph.json");
        File.WriteAllText(replacedGraph, File.ReadAllText(replacedGraph).Replace("Player.prefab", "Replaced.prefab"));
        var graphUri = $"/api/unity/asset-graph?projectPath={Uri.EscapeDataString(project.ProjectPath)}";

        var requested = await client.GetStringAsync(graphUri + "&snapshotId=" + replaced);
        var current = await client.GetStringAsync(graphUri);
        using var unknown = await client.GetAsync(graphUri + "&snapshotId=" + Guid.NewGuid().ToString("N"));

        StringAssert.Contains(requested, "Replaced.prefab");
        Assert.DoesNotContain("Replaced.prefab", current);
        Assert.AreEqual(HttpStatusCode.Conflict, unknown.StatusCode);
    }

    [TestMethod]
    [DataRow("asset-graph.json")]
    [DataRow("code-graph.json")]
    [DataRow("snapshot.json")]
    public async Task PartlyDeletedSet_IsConflict(string deletedFile)
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        await AnalyzeAndCommitAsync(client, project);
        var snapshotId = (await GetChangesAsync(client, project, "uncommitted")).SnapshotId!;
        // A newer publication deletes an old set file by file. This request reads the set during the deletion.
        File.Delete(Path.Combine(SetDirectory(project, snapshotId), deletedFile));

        using var response = await client.GetAsync(ChangesUri(project, "uncommitted") + "&snapshotId=" + snapshotId);

        Assert.AreEqual(HttpStatusCode.Conflict, response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static string SetDirectory(TestUnityProject project, string snapshotId) =>
        Path.Combine(UnityProjectPaths.GetDataDirectory(project.ProjectPath), "graphs", snapshotId);

    [TestMethod]
    [DataRow("commit:0123456789abcdef0123456789abcdef01234567")]
    [DataRow("since:--output=changes.txt")]
    [DataRow("commit:")]
    [DataRow("staged")]
    public async Task UnknownCommitOrSource_IsBadRequest(string source)
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        await AnalyzeAndCommitAsync(client, project);

        using var response = await client.GetAsync(ChangesUri(project, source));

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode, await response.Content.ReadAsStringAsync());
        Assert.IsFalse(File.Exists(Path.Combine(project.ProjectPath, "changes.txt")));
    }

    [TestMethod]
    public async Task FolderWithoutGit_IsNotFound()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();

        using var response = await client.GetAsync(ChangesUri(project, "uncommitted"));
        using var commits = await client.GetAsync($"/api/unity/commits?projectPath={Uri.EscapeDataString(project.ProjectPath)}");

        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode, await response.Content.ReadAsStringAsync());
        Assert.AreEqual(HttpStatusCode.NotFound, commits.StatusCode, await commits.Content.ReadAsStringAsync());
    }

    private static async Task<string> AnalyzeAndCommitAsync(HttpClient client, TestUnityProject project)
    {
        using var response = await client.PostAsJsonAsync("/api/unity/analysis", new UnityProjectRequest(project.ProjectPath));
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        File.WriteAllText(Path.Combine(RepositoryPath(project), ".gitignore"), "Library/\n");
        Git(project, "init", "--quiet");
        Git(project, "add", "-A");
        Git(project, "commit", "-m", "first");
        return Git(project, "rev-parse", "HEAD").Trim();
    }

    private static async Task<GitChangeSet> GetChangesAsync(HttpClient client, TestUnityProject project, string source,
        string? snapshotId = null)
    {
        using var response = await client.GetAsync(ChangesUri(project, source) + (snapshotId is null ? "" : "&snapshotId=" + snapshotId));
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<GitChangeSet>())!;
    }

    private static string ChangesUri(TestUnityProject project, string source) =>
        $"/api/unity/changes?projectPath={Uri.EscapeDataString(project.ProjectPath)}&source={Uri.EscapeDataString(source)}";

    private static string RepositoryPath(TestUnityProject project) => Path.GetDirectoryName(project.ProjectPath)!;

    private static string Git(TestUnityProject project, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = RepositoryPath(project), RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false
        };
        foreach (var argument in new[] { "-c", "user.name=Test", "-c", "user.email=test@example.invalid", "-c", "commit.gpgsign=false",
            "-c", "core.autocrlf=false" }.Concat(arguments))
            startInfo.ArgumentList.Add(argument);
        using var process = Process.Start(startInfo)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.AreEqual(0, process.ExitCode, $"git {string.Join(' ', arguments)}: {error}");
        return output.Result;
    }
}
