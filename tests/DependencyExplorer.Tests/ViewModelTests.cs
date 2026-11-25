using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AnalysisApi.Unity;
using DependencyExplorer.Core;
using DependencyExplorer.Core.ViewModels;

namespace DependencyExplorer.Tests;

[TestClass]
public sealed class ViewModelTests
{
    private string _project = "";

    [TestInitialize]
    public void CreateProject()
    {
        _project = Path.Combine(Path.GetTempPath(), "refscope-vm-" + Guid.NewGuid().ToString("N"));
        foreach (var folder in new[] { "Assets", "Packages", "ProjectSettings" }) Directory.CreateDirectory(Path.Combine(_project, folder));
    }

    [TestCleanup]
    public void DeleteProject() => Directory.Delete(_project, true);

    [TestMethod]
    public async Task DecliningTheExporterSendsNoAnalysis()
    {
        var posts = 0;
        var dialogs = new Dialogs { InstallExporter = false };
        var vm = Create(dialogs, request =>
        {
            if (request.Method == HttpMethod.Post) posts++;
            return Json(Info(exporterInstalled: false));
        });

        await vm.AnalyzeCommand.ExecuteAsync(null);

        Assert.AreEqual("Analysis cancelled. The required Unity exporter package was not installed.", vm.StatusText);
        Assert.AreEqual(0, posts);
        Assert.IsTrue(vm.IsIdle);
    }

    [TestMethod]
    public async Task OpenEditorAsksTheUserToCloseUnity()
    {
        var dialogs = new Dialogs();
        var vm = Create(dialogs, request => request.Method == HttpMethod.Post
            ? new HttpResponseMessage(HttpStatusCode.Conflict) { Content = JsonContent.Create(new { detail = MainViewModel.CloseUnityConflict["Analysis API (409): ".Length..] }) }
            : Json(Info(exporterInstalled: true)));

        await vm.AnalyzeCommand.ExecuteAsync(null);

        Assert.IsTrue(dialogs.ShowedCloseUnity);
        Assert.AreEqual(NoticeSeverity.Warning, vm.Notice?.Severity);
        Assert.AreEqual("Analysis paused. Close Unity before trying again.", vm.StatusText);
        Assert.IsTrue(vm.IsIdle);
    }

    [TestMethod]
    public async Task CleanupAfterARequestStartedSaysSo()
    {
        var pending = new TaskCompletionSource<HttpResponseMessage>();
        MainViewModel? vm = null;
        // A request starts while the dialog is open.
        var dialogs = new Dialogs { Cleanup = () => { _ = vm!.AnalyzeCommand.ExecuteAsync(null); return new CleanupChoice(true, false); } };
        vm = Create(dialogs, _ => pending.Task);

        await vm.CleanUpCommand.ExecuteAsync(null);

        Assert.AreEqual("Clean up skipped", vm.Notice?.Title);
        pending.SetCanceled();
    }

    [TestMethod]
    public void HighlightDoesNotSelectAgain()
    {
        var selected = new List<string>();
        var explorer = new ExplorerViewModel(id => { selected.Add(id); return Task.CompletedTask; });
        explorer.Show(GraphQueryService.BuildAssets("""{"items":[{"_guid":"a","_name":"A","_path":"Assets/A","_type":"Asset","_dependencies":[]}]}"""), null);

        explorer.Highlight("a");
        Assert.AreEqual("a", explorer.SelectedNode?.Id);
        Assert.AreEqual(0, selected.Count);

        explorer.SelectedNode = null;
        explorer.SelectedNode = explorer.Nodes[0];
        CollectionAssert.AreEqual(new[] { "a" }, selected);
    }

    [TestMethod]
    public void EdgeDetailsLeaveOutEmptyValues()
    {
        var inspector = new InspectorViewModel((_, _) => Task.CompletedTask);

        inspector.ShowEdge(new ViewEdge("a", "b", "UsesScript"), null);

        CollectionAssert.AreEqual(new[] { "Source", "Target", "Relationship", "Potential", "Sites" },
            inspector.EdgeRows.Select(row => row.Label).ToArray());
        Assert.AreEqual(InspectorViewModel.EdgeSection, inspector.Section);
    }

    private MainViewModel Create(Dialogs dialogs, Func<HttpRequestMessage, HttpResponseMessage> respond) =>
        Create(dialogs, request => Task.FromResult(respond(request)));

    private MainViewModel Create(Dialogs dialogs, Func<HttpRequestMessage, Task<HttpResponseMessage>> respond)
    {
        var http = new HttpClient(new Handler(respond)) { BaseAddress = new Uri("http://localhost/") };
        return new MainViewModel(http, dialogs) { ProjectPath = _project };
    }

    private UnityProjectInfo Info(bool exporterInstalled) =>
        new(_project, "2022.3.62f2", null, exporterInstalled, null, null, null, null, ProjectChanges.Full);

    private static HttpResponseMessage Json<T>(T value) =>
        new(HttpStatusCode.OK) { Content = JsonContent.Create(value, options: new JsonSerializerOptions(JsonSerializerDefaults.Web)) };

    private sealed class Dialogs : IShellDialogs
    {
        public bool InstallExporter { get; init; } = true;
        public bool ShowedCloseUnity { get; private set; }
        public Task<string?> PickFolderAsync() => Task.FromResult<string?>(null);
        public Task<bool> ConfirmExporterInstallationAsync() => Task.FromResult(InstallExporter);
        public Task ShowCloseUnityAsync() { ShowedCloseUnity = true; return Task.CompletedTask; }
        public Func<CleanupChoice?> Cleanup { get; init; } = () => null;
        public Task<CleanupChoice?> AskCleanupAsync(string projectPath) => Task.FromResult(Cleanup());
    }

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => respond(request);
    }
}
