using System.Runtime.ExceptionServices;

namespace CodeGraphExtractor;

/// <summary>Runs independent Roslyn work on all cores. Rethrows the first failure unwrapped, so callers keep their exception types.</summary>
internal static class ParallelWork
{
    /// <summary>Returns one result per item, in item order. The order keeps merged output deterministic.</summary>
    internal static TResult[] Map<TItem, TResult>(IReadOnlyList<TItem> items, CancellationToken cancellationToken,
        Func<TItem, TResult> map)
    {
        var results = new TResult[items.Count];
        try
        {
            Parallel.For(0, items.Count, new ParallelOptions { CancellationToken = cancellationToken },
                index => results[index] = map(items[index]));
        }
        catch (AggregateException exception)
        {
            ExceptionDispatchInfo.Capture(exception.Flatten().InnerExceptions[0]).Throw();
        }
        return results;
    }
}
