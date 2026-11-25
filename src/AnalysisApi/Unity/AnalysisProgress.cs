using System.Diagnostics;
using System.Text.Json;
using CodeGraphExtractor;

namespace AnalysisApi.Unity;

/// <summary>
/// Reports a running analysis. <paramref name="Stage"/> is null between stages.
/// <paramref name="RemainingSeconds"/> and <paramref name="Fraction"/> are null when a planned stage has no recorded duration,
/// for example in the first analysis of a project. <paramref name="RemainingSeconds"/> is also null while the running stage
/// takes longer than its recorded duration.
/// </summary>
public sealed record AnalysisProgress(string? Stage, double ElapsedSeconds, double? RemainingSeconds, double? Fraction);

/// <summary>Estimates the time left from the last recorded duration of each planned stage.</summary>
public static class StageEstimate
{
    public static readonly string[] UnityStages = ["unity"];
    public static readonly string[] RoslynStages = ["roslyn.load", "roslyn.compileCheck", "roslyn.codeGraph", "roslyn.codeAssetEdges", "write"];

    /// <summary>Returns the time left and the completed fraction. The fraction stays below 1 until the analysis ends.
    /// The time left is null while the running stage takes longer than its recorded duration: the estimate is then wrong.</summary>
    public static (double? Remaining, double? Fraction) Compute(IEnumerable<string> planned, IReadOnlyDictionary<string, double> history,
        IReadOnlyCollection<string> finished, string? current, double currentSeconds, double elapsedSeconds)
    {
        double remaining = 0;
        var overrun = false;
        foreach (var stage in planned.Where(stage => !finished.Contains(stage)))
        {
            if (!history.TryGetValue(stage, out var seconds)) return (null, null);
            if (stage == current && currentSeconds > seconds) overrun = true;
            remaining += stage == current ? Math.Max(0, seconds - currentSeconds) : seconds;
        }
        var total = elapsedSeconds + remaining;
        return (overrun ? null : remaining, total <= 0 ? 0 : Math.Min(0.99, elapsedSeconds / total));
    }

    private static string HistoryPath(string projectRoot) => Path.Combine(UnityProjectPaths.GetDataDirectory(projectRoot), "stage-times.json");

    public static Dictionary<string, double> ReadHistory(string projectRoot)
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(HistoryPath(projectRoot))) ?? []; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    /// <summary>Keeps the durations of the stages that did not run, so a C#-only analysis keeps the Unity estimate.</summary>
    public static void WriteHistory(string projectRoot, Dictionary<string, double> history, IEnumerable<StageTiming> stages)
    {
        // An exponential average of the runs. One slow or fast run moves the estimate only half the way.
        foreach (var stage in stages)
            history[stage.Stage] = history.TryGetValue(stage.Stage, out var earlier) ? (earlier + stage.Seconds) / 2 : stage.Seconds;
        try { File.WriteAllText(HistoryPath(projectRoot), JsonSerializer.Serialize(history)); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { /* The estimate is optional. */ }
    }
}

/// <summary>The state of one running analysis that the progress route reads.</summary>
internal sealed class RunningAnalysis(StageTimer timer, IReadOnlyList<string> planned, IReadOnlyDictionary<string, double> history)
{
    private readonly long start = Stopwatch.GetTimestamp();

    public AnalysisProgress Report()
    {
        var (stage, seconds) = timer.Current;
        var finished = timer.Stages.Select(s => s.Stage).ToHashSet();
        var elapsed = Stopwatch.GetElapsedTime(start).TotalSeconds;
        var (remaining, fraction) = StageEstimate.Compute(planned, history, finished, stage, seconds, elapsed);
        return new AnalysisProgress(stage, elapsed, remaining, fraction);
    }
}
