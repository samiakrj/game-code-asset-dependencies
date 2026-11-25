using AnalysisApi.Shared;
using AnalysisApi.Unity;

namespace DependencyExplorer.Core;

/// <summary>Creates the status text for analysis results and saved graph sets.</summary>
public static class AnalysisSummary
{
    /// <summary>Writes a count and its noun, for example "1 node" or "2,048 nodes".</summary>
    internal static string Count(int count, string noun) => $"{count:N0} {noun}{(count == 1 ? "" : "s")}";

    /// <summary>Describes when a graph set was created and from which commit, for example <c> (25/11/2026 14:02, commit abc12345)</c>.</summary>
    public static string DescribeSnapshot(GraphSnapshot snapshot)
    {
        var git = snapshot.Git is { } state
            ? $", commit {state.Commit[..8]}{(state.IsDirty ? " with uncommitted changes" : "")}" : "";
        return $" ({snapshot.CreatedUtc.ToLocalTime():g}{git})";
    }

    /// <summary>Describes the saved graph set against the current project files.</summary>
    public static string DescribeFreshness(ProjectChanges changes) => changes switch
    {
        ProjectChanges.None => "They are current.",
        ProjectChanges.Code => "C# files changed. Analyze updates the code graph without Unity.",
        _ => "The project changed. Analyze to update the graphs."
    };

    /// <summary>
    /// Gives the stage groups that took at least 10 % of the time and 0.1 s, for example <c> (Unity 8.3 s, Roslyn 1.5 s)</c>.
    /// The roslyn.* stages form the Roslyn group. The git and fingerprint stages form the Checks group.
    /// </summary>
    public static string DescribeLargestStages(ExtractionResult result)
    {
        var groups = result.Stages.GroupBy(stage => stage.Stage switch
            {
                "unity" => "Unity",
                "write" => "Write",
                "git" or "fingerprint" => "Checks",
                var name when name.StartsWith("roslyn.", StringComparison.Ordinal) => "Roslyn",
                var name => name
            })
            .Select(group => (Name: group.Key, Seconds: group.Sum(stage => stage.Seconds)))
            .Where(group => group.Seconds >= Math.Max(0.1, result.DurationSeconds * 0.1))
            .OrderByDescending(group => group.Seconds).ToArray();
        return groups.Length == 0 ? "" : $" ({string.Join(", ", groups.Select(group => $"{group.Name} {group.Seconds:N1} s"))})";
    }

    /// <summary>Lists each stage in the order it finished, then the total. Null when the result has no stages.</summary>
    /// <remarks>Publication is not a stage, so the stages add up to slightly less than the total.</remarks>
    public static string? DescribeStageTimes(ExtractionResult result) => result.Stages.Count == 0 ? null : string.Join(
        Environment.NewLine, result.Stages.Select(stage => $"{stage.Stage}: {stage.Seconds:N2} s")
            .Append($"Total: {result.DurationSeconds:N2} s (stages {result.Stages.Sum(stage => stage.Seconds):N2} s)"));

    /// <summary>
    /// Describes a running analysis, for example <c>Running Unity · 0:42 · about 2 min left</c>.
    /// Leaves out the time left when the API has no estimate.
    /// </summary>
    public static string DescribeProgress(AnalysisProgress progress)
    {
        var stage = progress.Stage switch
        {
            "unity" => "Running Unity",
            "write" => "Writing graphs",
            { } name when name.StartsWith("roslyn.", StringComparison.Ordinal) => "Reading C# code",
            _ => "Analyzing"
        };
        var elapsed = TimeSpan.FromSeconds(progress.ElapsedSeconds);
        var left = progress.RemainingSeconds switch
        {
            null => "",
            < 5 => " · almost done",
            < 60 and var seconds => $" · about {Math.Ceiling(seconds / 5) * 5:N0} s left",
            var seconds => $" · about {Math.Ceiling(seconds.Value / 60):N0} min left"
        };
        return $"{stage} · {(int)elapsed.TotalMinutes}:{elapsed.Seconds:00}{left}";
    }

    /// <summary>False when the API reused every graph. Its comparison then describes an earlier analysis.</summary>
    public static bool PublishedNewGraphSet(ExtractionResult result) =>
        !Enum.GetValues<GraphFileKind>().All(result.ReusedGraphs.Contains);

    /// <summary>Counts the nodes of loaded graphs, for example <c>15 assets, 33 code nodes, 1 Code-Asset relationships</c>.</summary>
    public static string DescribeCounts(IGraphQueryService asset, IGraphQueryService code, CodeAssetGraphAdapter codeAsset) =>
        $"{asset.Nodes.Count:N0} assets, {code.Nodes.Count:N0} code nodes, {codeAsset.Relationships.Count:N0} Code-Asset relationships";
}
