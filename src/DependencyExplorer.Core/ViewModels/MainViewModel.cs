using System.Net;
using AnalysisApi.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace DependencyExplorer.Core.ViewModels;

/// <summary>The project, analysis, graph mode, and node selection of the main window.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    /// <summary>The 409 message that the API returns when the project's Editor is open and must close first.</summary>
    internal const string CloseUnityConflict = "Analysis API (409): " + AnalysisApi.Unity.UnityProjectAnalyzer.CloseEditorForSetupDetail;

    private readonly AnalysisApiClient _api;
    private readonly IShellDialogs _dialogs;
    private CancellationTokenSource? _analysis;
    private CancellationTokenSource? _pathDebounce;
    private string? _selected;
    private string? _loadedSnapshotId;
    private GraphChanges? _analysisChanges;
    private ChangesView? _changesView;
    private int _selectionVersion;
    private bool _closed;
    // ponytail: a list with a cursor, like browser history. A new selection after Back drops the forward entries.
    private readonly List<string> _history = [];
    private int _historyIndex = -1;

    /// <summary>The largest number of selected nodes that Back and Forward remember. The oldest entry goes first.</summary>
    public const int MaxHistory = 50;

    /// <param name="http">A client for the Analysis API. The caller owns it.</param>
    public MainViewModel(HttpClient http, IShellDialogs dialogs)
    {
        _api = new AnalysisApiClient(http);
        _dialogs = dialogs;
        Explorer = new ExplorerViewModel(id => id == _selected ? Task.CompletedTask : SelectAsync(id));
        Inspector = new InspectorViewModel((id, fromChanges) =>
            fromChanges && id == _selected ? Task.CompletedTask : SelectAsync(id, fromChanges: fromChanges));
        GitChanges = new GitChangesViewModel(_api, () => ProjectPath, () => _loadedSnapshotId, OnGitChangesAsync, () => _closed);
    }

    public ExplorerViewModel Explorer { get; }
    public InspectorViewModel Inspector { get; }
    public GitChangesViewModel GitChanges { get; }

    /// <summary>The graph mode names, in <see cref="GraphMode"/> order.</summary>
    public static IReadOnlyList<string> Modes { get; } = ["Assets", "Code", "Code ↔ Assets"];

    /// <summary>The loaded graphs by mode. Empty until a project loads.</summary>
    public Dictionary<GraphMode, IGraphQueryService> Graphs { get; } = [];

    public IGraphQueryService? ActiveGraph => Graphs.GetValueOrDefault(Mode);
    public GraphMode Mode => (GraphMode)ModeIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(HasProject))]
    public partial string ProjectPath { get; set; } = "";

    [ObservableProperty] public partial string StatusText { get; private set; } = "Ready. Open a Unity project.";

    /// <summary>The completed fraction of the running analysis. Null when it is unknown: the progress bar then moves without a value.</summary>
    [ObservableProperty] public partial double? ProgressFraction { get; private set; }

    /// <summary>The stage, the elapsed time, and the time left of the running analysis. Null when no analysis runs.</summary>
    [ObservableProperty] public partial string? ProgressText { get; private set; }

    /// <summary>The time of each stage of the last analysis. Null before an analysis.</summary>
    [ObservableProperty] public partial string? StageTimes { get; private set; }

    /// <summary>A problem or result that needs the user's attention. Null hides the notice bar.</summary>
    [ObservableProperty] public partial Notice? Notice { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(BrowseCommand), nameof(AnalyzeCommand), nameof(RebuildCommand), nameof(CleanUpCommand), nameof(CancelCommand), nameof(OpenRecentCommand))]
    public partial bool IsBusy { get; private set; }

    /// <summary>True while a request runs that a path change must not interrupt.</summary>
    [ObservableProperty] public partial bool IsPathLocked { get; private set; }

    [ObservableProperty] public partial int ModeIndex { get; set; }
    [ObservableProperty] public partial bool IncludeTransitive { get; set; }
    [ObservableProperty] public partial bool IncludeImpact { get; set; }

    /// <summary>The focused graph that the renderer shows.</summary>
    [ObservableProperty] public partial GraphViewModel GraphView { get; private set; } = GraphViewModel.Empty;

    /// <summary>The size of the focused graph. Empty when no node is selected: the canvas then shows its own hint.</summary>
    [ObservableProperty] public partial string ViewStatus { get; set; } = "";

    /// <summary>The node counts of the loaded graphs. Empty before a project loads.</summary>
    [ObservableProperty] public partial string GraphSummary { get; private set; } = "";

    /// <summary>The projects that the user opened, most recent first. The window saves them.</summary>
    public System.Collections.ObjectModel.ObservableCollection<string> RecentProjects { get; } = [];

    public bool IsIdle => !IsBusy;
    public bool HasProject => TryValidateProject(ProjectPath) is not null;
    public string Title => TryValidateProject(ProjectPath) is { } path ? $"{Path.GetFileName(path)} — Refscope" : "Refscope";

    /// <summary>Selects a node, for example after a click in the graph.</summary>
    public Task SelectNodeAsync(string id) => SelectAsync(id);

    public bool CanGoBack => _historyIndex > 0;
    public bool CanGoForward => _historyIndex < _history.Count - 1;

    /// <summary>Selects the node that was selected before the current one.</summary>
    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void GoBack() => _ = SelectAsync(_history[--_historyIndex]);

    /// <summary>Selects the node again that <see cref="GoBackCommand"/> left.</summary>
    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void GoForward() => _ = SelectAsync(_history[++_historyIndex]);

    /// <summary>Shows the details of an edge that the user clicked in the graph.</summary>
    public void ShowEdge(ViewEdge edge) => Inspector.ShowEdge(edge, ActiveGraph);

    /// <summary>Stops pending work. Results that arrive later change nothing.</summary>
    public void Close()
    {
        _closed = true;
        _selectionVersion++;
        _pathDebounce?.Cancel();
        _analysis?.Cancel();
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task BrowseAsync()
    {
        try
        {
            if (await _dialogs.PickFolderAsync() is not { } folder) return;
            var path = UnityProjectValidator.Validate(folder);
            // A new path starts the saved-graph load. The same path raises no change, so load it here.
            if (path == ProjectPath) await LoadSavedGraphsAsync(path);
            else ProjectPath = path;
        }
        catch (Exception error) { Report(NoticeSeverity.Error, "Cannot open the folder", error.Message); }
    }

    /// <summary>Opens a recent project. A project that is no longer valid leaves the list.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task OpenRecentAsync(string folder)
    {
        if (TryValidateProject(folder) is not { } path)
        {
            RecentProjects.Remove(folder);
            Report(NoticeSeverity.Warning, "Project not found", $"{folder} is not a Unity project root. It was removed from the recent projects.");
            return;
        }
        if (path == ProjectPath) await LoadSavedGraphsAsync(path);
        else ProjectPath = path;
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task AnalyzeAsync() => RunAnalysisAsync(rebuild: false);

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task RebuildAsync() => RunAnalysisAsync(rebuild: true);

    [RelayCommand(CanExecute = nameof(IsBusy))]
    private void Cancel() => _analysis?.Cancel();

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task CleanUpAsync()
    {
        string path;
        try { path = UnityProjectValidator.Validate(ProjectPath); }
        catch (Exception error) { Report(NoticeSeverity.Error, "Select a project first", error.Message); return; }
        var choice = await _dialogs.AskCleanupAsync(path);
        if (choice is null || _closed) return;
        // A saved-graph load can start while the dialog is open. Tell the user that nothing was deleted.
        if (_analysis is not null)
        {
            Report(NoticeSeverity.Warning, "Clean up skipped", "Another request started. Nothing was deleted. Wait for the request to end, then try again.");
            return;
        }
        var removed = new List<string>();
        var notes = "";
        try
        {
            StartRequest(lockPath: true);
            StatusText = "Cleaning up…";
            if (choice.DeleteData)
            {
                await _api.DeleteProjectDataAsync(path, _analysis!.Token);
                removed.Add("the saved graphs");
            }
            if (choice.RemoveExporter)
            {
                if (await _api.RemoveExporterAsync(path, _analysis!.Token)) removed.Add("the exporter");
                else notes = " The project had no exporter package.";
            }
        }
        catch (OperationCanceledException) { notes = " Clean up cancelled."; }
        catch (Exception error) { notes = " Clean up failed: " + error.Message; }
        finally { EndRequest(); }
        if (_closed) return;
        // The loaded graphs can name the deleted exporter files, so any deletion clears them.
        if (removed.Count > 0) ClearGraphs();
        StatusText = ((removed.Count > 0 ? $"Removed {string.Join(" and ", removed)}." : "") + notes).Trim();
    }

    partial void OnProjectPathChanged(string value)
    {
        if (_analysis is null) ResetProject();
    }

    // Clears the graphs of the previous path. Loads the saved graphs of the new path once the user stops typing.
    private void ResetProject()
    {
        StatusText = "Project changed. Analyze to load its graphs.";
        Notice = null;
        ClearGraphs();
        _pathDebounce?.Cancel();
        var debounce = _pathDebounce = new CancellationTokenSource();
        _ = LoadAfterTypingAsync(debounce.Token);
    }

    private async Task LoadAfterTypingAsync(CancellationToken token)
    {
        try { await Task.Delay(500, token); }
        catch (OperationCanceledException) { return; }
        // A partly typed path is not a project root yet. Keep the current status, so typing shows no errors.
        if (TryValidateProject(ProjectPath) is { } path) await LoadSavedGraphsAsync(path);
    }

    partial void OnModeIndexChanged(int value)
    {
        RefreshAnalysisChanges();
        ResetSelection();
        RefreshNodes();
        Inspector.ShowDiagnostics(ActiveGraph);
    }

    partial void OnIncludeTransitiveChanged(bool value) => Reselect();
    partial void OnIncludeImpactChanged(bool value) => Reselect();

    private void Reselect()
    {
        if (_selected is { } id) _ = SelectAsync(id);
    }

    // Shows the published graphs at once, so the user does not wait for an analysis to explore them.
    private async Task LoadSavedGraphsAsync(string path)
    {
        if (_analysis is not null) return;
        AddRecentProject(path);
        string? status = null;
        try
        {
            // Keep the path box usable, so the load does not take focus from the user. A changed path discards this result below.
            StartRequest(lockPath: false);
            StatusText = "Reading saved graphs…";
            var info = await _api.GetProjectInfoAsync(path, _analysis!.Token);
            if (info.Snapshot is not { } snapshot || info.AssetGraph is null || info.CodeGraph is null || info.CodeAssetEdges is null)
                status = "No saved graphs. Analyze to create them. Save Unity changes before continuing.";
            // Keep the changes of this session's analysis only while they describe the loaded set.
            else if (await LoadGraphsAsync(path, snapshot.Id, _analysisChanges?.SnapshotId == snapshot.Id ? _analysisChanges : null,
                _analysis.Token) is not null)
                // The status bar shows the counts apart, so the message leaves them out.
                status = $"Loaded saved graphs{AnalysisSummary.DescribeSnapshot(snapshot)}. " + AnalysisSummary.DescribeFreshness(info.Changes);
        }
        catch (OperationCanceledException) { status = "Loading cancelled."; }
        catch (Exception error)
        {
            status = "Could not read saved graphs: " + error.Message;
            Report(NoticeSeverity.Error, "Could not read the saved graphs", error.Message);
        }
        finally { EndRequest(); }
        if (_closed) return;
        // The path can change while the requests run. A result for an earlier path is discarded, and the new path loads.
        if (status is not null && IsCurrentProject(path)) StatusText = status;
        else ResetProject();
    }

    // Reads the progress of the running analysis twice a second. A failed read skips one update; the analysis does not depend on it.
    private async Task PollProgressAsync(string path, CancellationToken token)
    {
        while (true)
        {
            try
            {
                await Task.Delay(500, token);
                if (await _api.GetProgressAsync(path, token) is not { } progress || !IsCurrentProject(path)) continue;
                ProgressFraction = progress.Fraction;
                ProgressText = AnalysisSummary.DescribeProgress(progress);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception) { /* The next read can succeed. */ }
        }
    }

    private async Task RunAnalysisAsync(bool rebuild)
    {
        if (_analysis is not null) return;
        try
        {
            var path = UnityProjectValidator.Validate(ProjectPath);
            StartRequest(lockPath: true);
            Notice = null;
            StageTimes = null;
            StatusText = "Checking for the Unity exporter package…";
            var token = _analysis!.Token;
            var info = await _api.GetProjectInfoAsync(path, token);
            token.ThrowIfCancellationRequested();
            if (!info.IsExporterPackageInstalled && !await _dialogs.ConfirmExporterInstallationAsync())
            {
                StatusText = "Analysis cancelled. The required Unity exporter package was not installed.";
                return;
            }
            token.ThrowIfCancellationRequested();
            StatusText = rebuild
                ? "Rebuilding… Unity import and extraction may take several minutes."
                : "Analyzing… Unchanged graphs are reused. Unity runs only when assets, settings, or the C# file list changed.";
            ExtractionResult result;
            using (var polling = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                var poll = PollProgressAsync(path, polling.Token);
                try { result = await _api.AnalyzeAsync(path, token, rebuild); }
                finally
                {
                    await polling.CancelAsync();
                    await poll;
                    ProgressFraction = null;
                    ProgressText = null;
                }
            }
            // Keep the loaded graphs, their changes, and the selection when the API reused the published set.
            if (result.SnapshotId == _loadedSnapshotId)
            {
                StatusText = $"The graphs are current. Checked in {result.DurationSeconds:N1} s.";
                StageTimes = AnalysisSummary.DescribeStageTimes(result);
                return;
            }
            StatusText = "Extraction completed. Loading graph engines…";
            // Read the changes before the graphs. A cancellation then leaves the previous graphs and changes in place.
            var changes = AnalysisSummary.PublishedNewGraphSet(result) ? await GraphChanges.ReadAsync(_api, path, result.SnapshotId, token) : null;
            var counts = await LoadGraphsAsync(path, result.SnapshotId, changes, token);
            if (_closed) return;
            if (counts is null) { ResetProject(); return; }
            var reused = result.ReusedGraphs.Count > 0 ? $" Reused: {string.Join(", ", result.ReusedGraphs)}." : "";
            StatusText = $"Analysis completed in {result.DurationSeconds:N1} s{AnalysisSummary.DescribeLargestStages(result)}.{reused}"
                + changes?.Describe();
            StageTimes = AnalysisSummary.DescribeStageTimes(result);
        }
        catch (OperationCanceledException) { StatusText = "Analysis cancelled or timed out. No new graph is displayed."; }
        catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.Conflict && error.Message == CloseUnityConflict)
        {
            StatusText = "Analysis paused. Close Unity before trying again.";
            Report(NoticeSeverity.Warning, "Close Unity", "Save your work, close the Unity Editor, then click Analyze again.");
            if (!_closed) await _dialogs.ShowCloseUnityAsync();
        }
        catch (Exception error)
        {
            StatusText = "Analysis failed: " + error.Message;
            Report(NoticeSeverity.Error, "Analysis failed", error.Message);
        }
        finally { EndRequest(); }
    }

    // Applies the graphs and their changes together. Returns null and applies nothing when the path changed meanwhile.
    private async Task<string?> LoadGraphsAsync(string path, string snapshotId, GraphChanges? changes, CancellationToken token)
    {
        // Download the set that snapshotId names. A publication by another client must not mix sets or change the IDs.
        var assets = await _api.GetAssetGraphAsync(path, token, snapshotId);
        var code = await _api.GetCodeGraphAsync(path, token, snapshotId);
        var codeAsset = await _api.GetCodeAssetEdgesAsync(path, token, snapshotId);
        var loaded = await Task.Run(() => GraphQueryService.BuildAll(assets, code, codeAsset), token);
        token.ThrowIfCancellationRequested();
        if (_closed || !IsCurrentProject(path)) return null;
        ResetSelection();
        Graphs[GraphMode.Asset] = loaded.Asset;
        Graphs[GraphMode.Code] = loaded.Code;
        Graphs[GraphMode.CodeAsset] = loaded.CodeAsset;
        _loadedSnapshotId = snapshotId;
        // The matched IDs belong to the replaced graphs.
        GitChanges.Reset();
        _analysisChanges = changes;
        RefreshAnalysisChanges();
        Inspector.Clear(_changesView);
        RefreshNodes();
        Inspector.ShowDiagnostics(ActiveGraph);
        GraphSummary = AnalysisSummary.DescribeCounts(loaded.Asset, loaded.Code, loaded.CodeAsset);
        return GraphSummary;
    }

    private void ClearGraphs()
    {
        Graphs.Clear();
        _loadedSnapshotId = null;
        _analysisChanges = null;
        _changesView = null;
        GraphSummary = "";
        StageTimes = null;
        GitChanges.Reset();
        ResetSelection();
        RefreshNodes();
        Inspector.ShowDiagnostics(null);
    }

    private void ResetSelection()
    {
        _selectionVersion++;
        _selected = null;
        Explorer.Highlight(null);
        Inspector.Clear(_changesView);
        Inspector.Section = InspectorViewModel.NodeSection;
        ViewStatus = "";
        GraphView = GraphViewModel.Empty;
        // The node IDs belong to the graph that the selection leaves, so the history starts again.
        _history.Clear();
        _historyIndex = -1;
        NotifyHistoryChanged();
    }

    // Adds a node to the history. The current entry is not added again, so Back, Forward, and a refresh add nothing.
    private void Visit(string id)
    {
        if (_historyIndex < 0 || _history[_historyIndex] != id)
        {
            _history.RemoveRange(_historyIndex + 1, _history.Count - _historyIndex - 1);
            _history.Add(id);
            if (_history.Count > MaxHistory) _history.RemoveAt(0);
            _historyIndex = _history.Count - 1;
        }
        NotifyHistoryChanged();
    }

    private void NotifyHistoryChanged()
    {
        GoBackCommand.NotifyCanExecuteChanged();
        GoForwardCommand.NotifyCanExecuteChanged();
    }

    private async Task SelectAsync(string id, bool keepQueryTab = false, bool fromChanges = false)
    {
        var graph = ActiveGraph;
        if (graph is null) return;
        Visit(id);
        _selected = id;
        Explorer.Highlight(id);
        var version = ++_selectionVersion;
        var transitive = IncludeTransitive;
        var impact = IncludeImpact;
        try
        {
            var selection = await Task.Run(() => graph.Select(id, transitive, impact));
            if (_closed || version != _selectionVersion) return;
            Inspector.ShowNode(selection, _changesView, keepQueryTab, fromChanges);
            var view = selection.View;
            if (GitChanges.ChangedNodes is { } changed)
                view = view with { Nodes = view.Nodes.Select(n => n with { Changed = changed.Contains(n.Id) }).ToArray() };
            ViewStatus = $"{AnalysisSummary.Count(view.Nodes.Count, "node")} · {AnalysisSummary.Count(view.Edges.Count, "edge")}" +
                (view.OmittedNodes + view.OmittedEdges == 0 ? "" : $" · {view.OmittedNodes} nodes and {view.OmittedEdges} edges hidden");
            GraphView = view;
        }
        catch (Exception error) { if (version == _selectionVersion) ViewStatus = "Query failed: " + error.Message; }
    }

    // Only the canvas marks change, so keep the open relation list.
    private async Task OnGitChangesAsync()
    {
        RefreshNodes();
        if (_selected is { } id) await SelectAsync(id, keepQueryTab: true);
    }

    private void RefreshNodes() => Explorer.Show(ActiveGraph, GitChanges.ChangedNodes);

    // Recomputes the changes of the current mode. Runs when the changes, the graphs, or the mode change.
    private void RefreshAnalysisChanges() =>
        _changesView = _analysisChanges is { } changes && ActiveGraph is { } graph ? ChangesView.Create(changes, Mode, graph) : null;

    private void StartRequest(bool lockPath)
    {
        _analysis = new CancellationTokenSource();
        IsBusy = true;
        IsPathLocked = lockPath;
        // A started request replaces a pending saved-graph load.
        _pathDebounce?.Cancel();
    }

    private void EndRequest()
    {
        _analysis?.Dispose();
        _analysis = null;
        if (_closed) return;
        IsBusy = false;
        IsPathLocked = false;
    }

    private void Report(NoticeSeverity severity, string title, string message)
    {
        if (!_closed) Notice = new Notice(severity, title, message);
    }

    // Compares normalized paths, so spaces around a typed path do not make its result stale.
    private bool IsCurrentProject(string path) => TryValidateProject(ProjectPath) == path;

    private void AddRecentProject(string path)
    {
        var existing = RecentProjects.FirstOrDefault(item => string.Equals(item, path, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) RecentProjects.Remove(existing);
        RecentProjects.Insert(0, path);
        while (RecentProjects.Count > AppSettings.MaxRecentProjects) RecentProjects.RemoveAt(RecentProjects.Count - 1);
    }

    private static string? TryValidateProject(string? path)
    {
        try { return UnityProjectValidator.Validate(path); }
        catch (Exception error) when (error is ArgumentException or IOException or NotSupportedException or System.Security.SecurityException)
        {
            return null;
        }
    }
}
