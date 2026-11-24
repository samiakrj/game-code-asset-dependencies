using System.Text.Json;
using AnalysisApi.Shared;

namespace AnalysisApi.Unity;

/// <summary>Lists the project paths that a git source changed and finds the matching nodes in the published graphs.</summary>
internal static class GitChangeSets
{
    public static GitChangeSet Read(string projectRootPath, string source, string graphDirectory, string? snapshotId)
    {
        var separator = source.IndexOf(':');
        var kind = separator < 0 ? source : source[..separator];
        var revision = separator < 0 ? null : source[(separator + 1)..];
        if (kind is not ("uncommitted" or "commit" or "since") || (kind == "uncommitted") != (revision is null))
            throw new ApiProblemException(StatusCodes.Status400BadRequest, "The change source is invalid.",
                "Use uncommitted, commit:<sha>, or since:<sha>.");
        var prefix = ReadPrefix(projectRootPath);
        var commit = revision is null
            ? GraphSnapshots.RunGit(projectRootPath, "rev-parse", "--verify", "--quiet", "HEAD")?.Trim()
            : ResolveCommit(projectRootPath, revision);
        var paths = (kind switch
        {
            "uncommitted" => ReadStatus(projectRootPath, prefix),
            // A merge commit lists the changes from its first parent. --no-renames lists the old path of a rename too.
            "commit" => Git(projectRootPath, "show", "--name-only", "--relative", "--format=", "--no-renames",
                "--diff-merges=first-parent", "-z", commit!),
            _ => Git(projectRootPath, "diff", "--name-only", "--relative", "--no-renames", "-z", commit!).Concat(Untracked(projectRootPath))
        }).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

        var assets = ReadNodePaths(UnityGraphFiles.GetGraphFilePath(graphDirectory, GraphFileKind.AssetGraph), "items",
            node => node.GetProperty("_guid").GetString()!,
            node => node.TryGetProperty("_path", out var path) ? [path.GetString()!] : []);
        var code = ReadNodePaths(UnityGraphFiles.GetGraphFilePath(graphDirectory, GraphFileKind.CodeGraph), "nodes",
            node => node.GetProperty("id").GetString()!,
            node => node.GetProperty("declarations").EnumerateArray().Select(declaration => declaration.GetProperty("filePath").GetString()!));
        var assetNodes = new SortedSet<string>(StringComparer.Ordinal);
        var codeNodes = new SortedSet<string>(StringComparer.Ordinal);
        var unmatched = new List<string>();
        foreach (var path in paths)
        {
            // A .meta file belongs to the asset that has the same path without the extension.
            var matchedAssets = assets[path.EndsWith(".meta", StringComparison.Ordinal) ? path[..^".meta".Length] : path];
            var matchedCode = code[path];
            if (!matchedAssets.Any() && !matchedCode.Any()) unmatched.Add(path);
            assetNodes.UnionWith(matchedAssets);
            codeNodes.UnionWith(matchedCode);
        }
        return new GitChangeSet(source, commit, snapshotId, paths, assetNodes.ToArray(), codeNodes.ToArray(), unmatched);
    }

    /// <summary>Lists the newest commits that changed files in the project folder. Newest first.</summary>
    public static GitCommit[] ReadCommits(string projectRootPath, int limit)
    {
        ReadPrefix(projectRootPath);
        // A repository without a commit has no history.
        if (GraphSnapshots.RunGit(projectRootPath, "rev-parse", "--verify", "--quiet", "HEAD") is null) return [];
        return Git(projectRootPath, "log", "-z", $"--max-count={Math.Clamp(limit, 1, 500)}", "--format=%H%x1f%an%x1f%aI%x1f%s", "--", ".")
            .Select(entry => entry.Split('\u001f'))
            .Select(fields => new GitCommit(fields[0], fields[3], fields[1], DateTimeOffset.Parse(fields[2], System.Globalization.CultureInfo.InvariantCulture)))
            .ToArray();
    }

    private static string ReadPrefix(string projectRootPath) =>
        GraphSnapshots.RunGit(projectRootPath, "rev-parse", "--show-prefix")?.Trim()
        ?? throw new ApiProblemException(StatusCodes.Status404NotFound, "The project is not in a git work tree.",
            "Put the project in a git repository and install the git command line.");

    // The value comes from the request. --end-of-options stops git from reading it as an option.
    private static string ResolveCommit(string projectRootPath, string revision) =>
        GraphSnapshots.RunGit(projectRootPath, "rev-parse", "--verify", "--quiet", "--end-of-options", revision + "^{commit}")?.Trim()
        ?? throw new ApiProblemException(StatusCodes.Status400BadRequest, "The commit was not found.",
            $"'{revision}' does not identify a commit in the project's repository.");

    // Porcelain paths start at the repository root, so remove the project prefix. -uall lists files in new folders.
    private static IEnumerable<string> ReadStatus(string projectRootPath, string prefix)
    {
        var entries = Git(projectRootPath, "status", "--porcelain", "-z", "-uall", "--", ".");
        for (var i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            if (entry[3..].StartsWith(prefix, StringComparison.Ordinal)) yield return entry[(3 + prefix.Length)..];
            // With -z, the next entry of a rename or copy is the original path.
            if ((entry[0] is 'R' or 'C' || entry[1] is 'R' or 'C') && ++i < entries.Length
                && entries[i].StartsWith(prefix, StringComparison.Ordinal))
                yield return entries[i][prefix.Length..];
        }
    }

    private static string[] Untracked(string projectRootPath) =>
        Git(projectRootPath, "ls-files", "--others", "--exclude-standard", "-z");

    private static string[] Git(string projectRootPath, params string[] arguments) =>
        (GraphSnapshots.RunGit(projectRootPath, arguments)
            ?? throw new InvalidOperationException($"git {arguments[0]} failed in '{projectRootPath}'."))
        .Split('\0', StringSplitOptions.RemoveEmptyEntries);

    // A graph that was not generated matches no path.
    private static ILookup<string, string> ReadNodePaths(string graphPath, string nodeArray,
        Func<JsonElement, string> readId, Func<JsonElement, IEnumerable<string>> readPaths)
    {
        if (!File.Exists(graphPath)) return Array.Empty<string>().ToLookup(path => path, StringComparer.Ordinal);
        using var document = JsonDocument.Parse(File.ReadAllBytes(graphPath));
        return document.RootElement.GetProperty(nodeArray).EnumerateArray()
            .SelectMany(node => readPaths(node).Select(path => (Path: path, Id: readId(node))))
            .ToLookup(entry => entry.Path, entry => entry.Id, StringComparer.Ordinal);
    }
}
