using System.Diagnostics;

namespace CodeGraphExtractor;

/// <summary>Records stage durations in the order that the stages finish.</summary>
public sealed class StageTimer
{
    private readonly List<StageTiming> stages = [];

    public IReadOnlyList<StageTiming> Stages => stages;

    private void Add(string stage, double seconds) => stages.Add(new StageTiming(stage, Math.Round(seconds, 3)));

    public T Measure<T>(string stage, Func<T> action)
    {
        var stopwatch = Stopwatch.StartNew();
        try { return action(); }
        finally { Add(stage, stopwatch.Elapsed.TotalSeconds); }
    }

    public void Measure(string stage, Action action) => Measure(stage, () => { action(); return 0; });

    public async Task MeasureAsync(string stage, Func<Task> action)
    {
        var stopwatch = Stopwatch.StartNew();
        try { await action(); }
        finally { Add(stage, stopwatch.Elapsed.TotalSeconds); }
    }
}
