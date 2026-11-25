using System.Diagnostics;

namespace CodeGraphExtractor;

/// <summary>Records stage durations in the order that the stages finish. Other threads can read the running stage.</summary>
public sealed class StageTimer
{
    private readonly Lock gate = new();
    private readonly List<StageTiming> stages = [];
    private string? current;
    private long currentStart;

    /// <summary>A copy of the finished stages.</summary>
    public IReadOnlyList<StageTiming> Stages { get { lock (gate) return [.. stages]; } }

    /// <summary>The running stage and its duration so far. The stage is null between stages.</summary>
    public (string? Stage, double Seconds) Current
    {
        get { lock (gate) return (current, current is null ? 0 : Stopwatch.GetElapsedTime(currentStart).TotalSeconds); }
    }

    private long Start(string stage)
    {
        var start = Stopwatch.GetTimestamp();
        lock (gate) { current = stage; currentStart = start; }
        return start;
    }

    private void Finish(string stage, long start)
    {
        var seconds = Math.Round(Stopwatch.GetElapsedTime(start).TotalSeconds, 3);
        lock (gate) { stages.Add(new StageTiming(stage, seconds)); current = null; }
    }

    public T Measure<T>(string stage, Func<T> action)
    {
        var start = Start(stage);
        try { return action(); }
        finally { Finish(stage, start); }
    }

    public void Measure(string stage, Action action) => Measure(stage, () => { action(); return 0; });

    public async Task MeasureAsync(string stage, Func<Task> action)
    {
        var start = Start(stage);
        try { await action(); }
        finally { Finish(stage, start); }
    }
}
