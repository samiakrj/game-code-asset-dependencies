using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace DependencyExplorer.Core.ViewModels;

/// <summary>Filters the graphs to the nodes whose files git reports as changed.</summary>
/// <param name="projectPath">Gives the project of the loaded graphs.</param>
/// <param name="snapshotId">Gives the graph set on screen, so the changes match it and not a set that another client published later.</param>
/// <param name="changed">Runs after the matched nodes change.</param>
public sealed partial class GitChangesViewModel(AnalysisApiClient api, Func<string> projectPath, Func<string?> snapshotId,
    Func<Task> changed, Func<bool> isClosed) : ObservableObject
{
    /// <summary>The change sources, in <see cref="SourceIndex"/> order.</summary>
    public static IReadOnlyList<string> Sources { get; } = ["All", "Uncommitted", "Commit…", "Since commit…"];

    private Dictionary<string, string> _commitShas = [];  // Commit list text to full SHA.
    private string? _commitsPath;  // The project whose history fills Commits.
    private string? _commitSha;  // The commit for Commit… and Since commit….
    private int _changesVersion;
    private int _commitsVersion;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsCommit), nameof(CanRefresh))]
    public partial int SourceIndex { get; set; }

    [ObservableProperty] public partial IReadOnlyList<string>? Commits { get; private set; }
    [ObservableProperty] public partial string? SelectedCommit { get; set; }
    [ObservableProperty] public partial string CommitText { get; set; } = "";
    [ObservableProperty] public partial bool IsCommitListOpen { get; set; }
    [ObservableProperty] public partial string Info { get; private set; } = "";
    [ObservableProperty] public partial string? InfoDetails { get; private set; }

    /// <summary>True for the sources that need a commit.</summary>
    public bool NeedsCommit => SourceIndex >= 2;

    /// <summary>True when a source other than All is selected.</summary>
    public bool CanRefresh => SourceIndex != 0;

    /// <summary>The asset and code node IDs that the selected changes match. Null shows all nodes.</summary>
    public IReadOnlySet<string>? ChangedNodes { get; private set; }

    /// <summary>Counts the git-change reads. Tests use it to check that browsing the commit list reads nothing.</summary>
    public int Requests => _changesVersion;

    /// <summary>Sets the source to All and forgets the commit history, for example after the project changes.</summary>
    public void Reset()
    {
        SourceIndex = 0;
        _commitsPath = _commitSha = null;
        _commitShas = [];
        Commits = null;
        CommitText = "";
        _commitsVersion++;
    }

    /// <summary>Applies a commit from the list. Does nothing when it is the commit on screen.</summary>
    public async Task ApplySelectedCommitAsync(string? item)
    {
        // A new commit list selects the shown commit again. Do not read the same changes again.
        if (item is null || !_commitShas.TryGetValue(item, out var sha) || sha == _commitSha) return;
        _commitSha = sha;
        await RefreshChangesAsync();
    }

    /// <summary>Applies a list item or a typed revision, such as a SHA, and closes the list.</summary>
    public async Task ApplyRevisionAsync(string? text)
    {
        text = text?.Trim() ?? "";
        var sha = text.Length == 0 ? null : _commitShas.GetValueOrDefault(text) ?? text;
        IsCommitListOpen = false;
        if (sha == _commitSha) return;  // The selection already shows these changes.
        _commitSha = sha;
        await RefreshChangesAsync();
    }

    /// <summary>Reads the commit history and the git changes again.</summary>
    [RelayCommand]
    private async Task RefreshAsync()
    {
        _commitsPath = null;
        await ShowChangesAsync();
    }

    partial void OnSourceIndexChanged(int value) => _ = ShowChangesAsync();

    private async Task ShowChangesAsync()
    {
        _commitsVersion++;  // A history request from an earlier selection must not change this view.
        await RefreshChangesAsync();
        if (!NeedsCommit) return;
        await LoadCommitsAsync();
        // Show the history at once when no commit is selected yet.
        if (_commitSha is null && _commitShas.Count > 0 && NeedsCommit) IsCommitListOpen = true;
    }

    private async Task LoadCommitsAsync()
    {
        var path = projectPath();
        if (_commitsPath == path) return;
        var version = _commitsVersion;
        bool IsCurrent() => !isClosed() && version == _commitsVersion && NeedsCommit;
        try
        {
            var commits = await api.GetCommitsAsync(path, CancellationToken.None);
            if (!IsCurrent()) return;
            var shas = new Dictionary<string, string>();
            foreach (var commit in commits)
                shas.TryAdd($"{commit.Sha[..8]}  {commit.Subject}  ·  {commit.Author}, {commit.Date.LocalDateTime:yyyy-MM-dd HH:mm}", commit.Sha);
            _commitShas = shas;
            Commits = shas.Keys.ToArray();
            _commitsPath = path;
            // A new list clears the selection. Show the selected commit again.
            if (shas.FirstOrDefault(pair => pair.Value == _commitSha).Key is { } selected) SelectedCommit = selected;
            if (commits.Count == 0) Info = "The project folder has no commits. Type a revision and press Enter.";
        }
        // Catch a stale error too. An exception from this fire-and-forget path stops the app.
        catch (Exception error) { if (IsCurrent()) Info = "Could not read the commit history: " + error.Message; }
    }

    private async Task RefreshChangesAsync()
    {
        var version = ++_changesVersion;
        var source = SourceIndex switch
        {
            1 => "uncommitted",
            2 when _commitSha is not null => "commit:" + _commitSha,
            3 when _commitSha is not null => "since:" + _commitSha,
            _ => null
        };
        ChangedNodes = null;
        InfoDetails = null;
        Info = NeedsCommit && source is null ? "Select a commit, or type a SHA and press Enter." : "";
        if (source is not null)
        {
            try
            {
                Info = "Reading git changes…";
                var changes = await api.GetChangesAsync(projectPath(), source, CancellationToken.None, snapshotId());
                if (isClosed() || version != _changesVersion) return;
                ChangedNodes = changes.AssetNodes.Concat(changes.CodeNodes).ToHashSet(StringComparer.Ordinal);
                var scope = SourceIndex switch { 2 => $"In {changes.Commit?[..8]}: ", 3 => $"Since {changes.Commit?[..8]}: ", _ => "" };
                // Each mode lists only its own nodes, so give the asset and code counts apart.
                Info = $"{scope}{AnalysisSummary.Count(changes.Paths.Count, "changed file")}: {AnalysisSummary.Count(changes.AssetNodes.Count, "asset")}, " +
                    $"{AnalysisSummary.Count(changes.CodeNodes.Count, "code type")}. {changes.UnmatchedPaths.Count:N0} " +
                    $"{(changes.UnmatchedPaths.Count == 1 ? "file matches" : "files match")} no node.";
                if (changes.UnmatchedPaths.Count > 0)
                    InfoDetails = "Files that match no node:\n" + string.Join("\n", changes.UnmatchedPaths.Take(40));
            }
            catch (Exception error)
            {
                if (isClosed() || version != _changesVersion) return;
                ChangedNodes = new HashSet<string>();
                Info = "Could not read git changes: " + error.Message;
            }
        }
        await changed();
    }
}
