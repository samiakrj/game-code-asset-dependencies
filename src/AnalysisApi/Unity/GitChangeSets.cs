using System.Text.Json;
using AnalysisApi.Shared;
using CodeGraphExtractor;

namespace AnalysisApi.Unity;

/// <summary>Lists the project paths that a git source changed and finds the matching nodes in one graph set.</summary>
internal static class GitChangeSets
{
    /// <param name="requested">True when the client named the graph set. A newer analysis can delete such a set during the request.</param>
    public static GitChangeSet Read(string projectRootPath, string source, string graphDirectory, bool requested)
    {
        // The snapshot tells which graphs the set has. A graph that the snapshot lists and that is absent was deleted.
        var snapshot = GraphSnapshots.Read(graphDirectory);
        if (requested && snapshot is null) throw GraphSetRemoved();
        var separator = source.IndexOf(':');
        var kind = separator < 0 ? source : source[..separator];
        var revision = separator < 0 ? null : source[(separator + 1)..];
        if (kind is not ("uncommitted" or "commit" or "since") || (kind == "uncommitted") != (revision is null))
            throw new ApiProblemException(StatusCodes.Status400BadRequest, "The change source is invalid.",
                "Use uncommitted, commit:<sha>, or since:<sha>.");
        RequireWorkTree(projectRootPath);
        var commit = revision is null
            ? GraphSnapshots.RunGit(projectRootPath, "rev-parse", "--verify", "--quiet", "HEAD")?.Trim()
            : ResolveCommit(projectRootPath, revision);
        // A commit on another branch: list the changes after the branch point, not the files of the other branch.
        var from = kind == "since" ? GraphSnapshots.RunGit(projectRootPath, "merge-base", commit!, "HEAD")?.Trim() ?? commit : commit;
        // --no-renames lists the old path of a rename too.
        var paths = (kind == "commit"
            // A merge commit lists the changes from its first parent. -m --first-parent works before git 2.31 too.
            // --no-show-signature keeps gpg text out of the output when log.showSignature is set.
            ? GraphFolderPaths(projectRootPath, "show", "--name-only", "--relative", "--format=", "--no-renames", "--no-show-signature",
                "-m", "--first-parent", "-z", commit!)
            // Uncommitted is since HEAD. Without a commit, every file in the index is new.
            // --cached finds a staged edit whose work-tree file is the same as the commit again.
            : (from is null ? GraphFolderPaths(projectRootPath, "ls-files", "-z")
                    : GraphFolderPaths(projectRootPath, "diff", "--name-only", "--relative", "--no-renames", "-z", from)
                        .Concat(GraphFolderPaths(projectRootPath, "diff", "--cached", "--name-only", "--relative", "--no-renames", "-z", from)))
                .Concat(GraphFolderPaths(projectRootPath, "ls-files", "--others", "--exclude-standard", "-z")))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

        // With core.ignorecase, git keeps the old capitals of a case-only rename. Unity and Roslyn use the new ones.
        var comparer = GraphSnapshots.RunGit(projectRootPath, "config", "--bool", "core.ignorecase")?.Trim() == "true"
            ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var assets = ReadNodePaths(UnityGraphFiles.GetGraphFilePath(graphDirectory, GraphFileKind.AssetGraph), snapshot?.AssetGraph is not null,
            "items", comparer,
            node => node.GetProperty("_guid").GetString()!,
            node => node.TryGetProperty("_path", out var path) ? [path.GetString()!] : []);
        var code = ReadNodePaths(UnityGraphFiles.GetGraphFilePath(graphDirectory, GraphFileKind.CodeGraph), snapshot?.CodeGraph is not null,
            "nodes", comparer,
            node => node.GetProperty("id").GetString()!,
            node => node.GetProperty("declarations").EnumerateArray().Select(declaration => declaration.GetProperty("filePath").GetString()!));
        var assetNodes = new SortedSet<string>(StringComparer.Ordinal);
        var codeNodes = new SortedSet<string>(StringComparer.Ordinal);
        var unmatched = new List<string>();
        foreach (var path in paths)
        {
            // A .meta file belongs to the asset that has the same path without the extension.
            // Unity names an embedded package folder Packages/<package name> in asset paths, whatever the folder name is.
            var matchedAssets = assets[UnityProjectPaths.ToUnityAssetPath(projectRootPath,
                path.EndsWith(".meta", StringComparison.Ordinal) ? path[..^".meta".Length] : path)];
            var matchedCode = code[path];
            if (!matchedAssets.Any() && !matchedCode.Any()) unmatched.Add(path);
            assetNodes.UnionWith(matchedAssets);
            codeNodes.UnionWith(matchedCode);
        }
        return new GitChangeSet(commit, snapshot?.Id, paths, assetNodes.ToArray(), codeNodes.ToArray(), unmatched);
    }

    /// <summary>Lists the newest commits that changed files in the project folder. Newest first.</summary>
    public static GitCommit[] ReadCommits(string projectRootPath)
    {
        RequireWorkTree(projectRootPath);
        // A repository without a commit has no history.
        if (GraphSnapshots.RunGit(projectRootPath, "rev-parse", "--verify", "--quiet", "HEAD") is null) return [];
        return Git(projectRootPath, "log", "-z", "--no-show-signature", "--max-count=100", "--format=%H%x1f%an%x1f%aI%x1f%s", "--", ".")
            .Select(entry => entry.Split('\u001f'))
            .Select(fields => new GitCommit(fields[0], fields[3], fields[1], DateTimeOffset.Parse(fields[2], System.Globalization.CultureInfo.InvariantCulture)))
            .ToArray();
    }

    private static void RequireWorkTree(string projectRootPath) =>
        _ = GraphSnapshots.RunGit(projectRootPath, "rev-parse", "--show-prefix")
        ?? throw new ApiProblemException(StatusCodes.Status404NotFound, "The project is not in a git work tree.",
            "Put the project in a git repository and install the git command line.");

    // The value comes from the request. --end-of-options stops git from reading it as an option.
    private static string ResolveCommit(string projectRootPath, string revision) =>
        GraphSnapshots.RunGit(projectRootPath, "rev-parse", "--verify", "--quiet", "--end-of-options", revision + "^{commit}")?.Trim()
        ?? throw new ApiProblemException(StatusCodes.Status400BadRequest, "The commit was not found.",
            $"'{revision}' does not identify a commit in the project's repository.");

    // Only the folders that the graphs read. An unignored Library/ or Temp/ folder can hold many thousand files.
    private static string[] GraphFolderPaths(string projectRootPath, params string[] arguments) =>
        Git(projectRootPath, [.. arguments, "--", "Assets", "Packages", "ProjectSettings"]);

    // ponytail: fixed 60 s limit for one git command. Make it a setting when a repository needs more.
    private static string[] Git(string projectRootPath, params string[] arguments) =>
        (GraphSnapshots.RunGit(projectRootPath, TimeSpan.FromSeconds(60), arguments, out var error)
            ?? throw new InvalidOperationException($"git {arguments[0]} failed in '{projectRootPath}': {error}"))
        .Split('\0', StringSplitOptions.RemoveEmptyEntries);

    internal static ApiProblemException GraphSetRemoved() =>
        new(StatusCodes.Status409Conflict, "The graph set is no longer available.",
            "Load the current graphs again. The API keeps only the current and the replaced graph set.");

    // A graph that was not generated matches no path.
    private static ILookup<string, string> ReadNodePaths(string graphPath, bool generated, string nodeArray, StringComparer comparer,
        Func<JsonElement, string> readId, Func<JsonElement, IEnumerable<string>> readPaths)
    {
        if (!File.Exists(graphPath))
            return generated ? throw GraphSetRemoved() : Array.Empty<string>().ToLookup(path => path, comparer);
        byte[] bytes;
        try { bytes = File.ReadAllBytes(graphPath); }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException) { throw GraphSetRemoved(); }
        using var document = JsonDocument.Parse(bytes);
        return document.RootElement.GetProperty(nodeArray).EnumerateArray()
            .SelectMany(node => readPaths(node).Select(path => (Path: path, Id: readId(node))))
            .ToLookup(entry => entry.Path, entry => entry.Id, comparer);
    }
}
