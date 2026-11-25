using DependencyExplorer.Core;
using DependencyExplorer.Core.ViewModels;

namespace DependencyExplorer.Tests;

[TestClass]
public sealed class SettingsTests
{
    private string _folder = "";
    private string File => Path.Combine(_folder, "settings.json");

    [TestInitialize]
    public void CreateFolder() => _folder = Path.Combine(Path.GetTempPath(), "refscope-settings-" + Guid.NewGuid().ToString("N"));

    [TestCleanup]
    public void DeleteFolder()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    [TestMethod]
    public void SavedSettingsLoadAgain()
    {
        var store = new SettingsStore(File);
        var saved = new AppSettings { Theme = "Dark", RecentProjects = ["C:/a", "C:/b"], ExplorerOpen = false, WindowWidth = 1200 };

        store.Save(saved);
        var loaded = store.Load();

        Assert.AreEqual("Dark", loaded.Theme);
        CollectionAssert.AreEqual(new[] { "C:/a", "C:/b" }, loaded.RecentProjects.ToArray());
        Assert.IsFalse(loaded.ExplorerOpen);
        Assert.AreEqual(1200, loaded.WindowWidth);
        Assert.IsFalse(System.IO.File.Exists(File + ".tmp"));
    }

    [TestMethod]
    public void DamagedFileGivesDefaultsAndIsKept()
    {
        Directory.CreateDirectory(_folder);
        System.IO.File.WriteAllText(File, "{ not json");

        var loaded = new SettingsStore(File).Load();

        Assert.AreEqual(new AppSettings().Theme, loaded.Theme);
        Assert.IsTrue(System.IO.File.Exists(File + ".bak"));
        Assert.IsFalse(System.IO.File.Exists(File));
    }

    [TestMethod]
    public void NullRecentProjectsGiveAnEmptyList()
    {
        Directory.CreateDirectory(_folder);
        System.IO.File.WriteAllText(File, """{ "recentProjects": null }""");
        Assert.AreEqual(0, new SettingsStore(File).Load().RecentProjects.Count);

        System.IO.File.WriteAllText(File, """{ "recentProjects": ["C:/a", null] }""");
        CollectionAssert.AreEqual(new[] { "C:/a" }, new SettingsStore(File).Load().RecentProjects.ToArray());
    }

    [TestMethod]
    public void NullPathKeepsNothing()
    {
        var store = new SettingsStore(null);
        store.Save(new AppSettings { Theme = "Dark" });
        Assert.AreEqual("Default", store.Load().Theme);
    }

    [TestMethod]
    public async Task MissingRecentProjectLeavesTheList()
    {
        var vm = new MainViewModel(new HttpClient(), new NoDialogs());
        vm.RecentProjects.Add(_folder);

        await vm.OpenRecentCommand.ExecuteAsync(_folder);

        Assert.AreEqual(0, vm.RecentProjects.Count);
        Assert.AreEqual(NoticeSeverity.Warning, vm.Notice?.Severity);
    }

    private sealed class NoDialogs : IShellDialogs
    {
        public Task<string?> PickFolderAsync() => Task.FromResult<string?>(null);
        public Task<bool> ConfirmExporterInstallationAsync() => Task.FromResult(false);
        public Task ShowCloseUnityAsync() => Task.CompletedTask;
        public Task<CleanupChoice?> AskCleanupAsync(string projectPath) => Task.FromResult<CleanupChoice?>(null);
    }
}
