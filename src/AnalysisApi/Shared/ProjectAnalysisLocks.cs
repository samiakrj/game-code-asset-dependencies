using System.Collections.Concurrent;

namespace AnalysisApi.Shared;

/// <summary>Allows one extraction for each project at a time within this API process.</summary>
public sealed class ProjectAnalysisLocks
{
    private readonly ConcurrentDictionary<string, byte> runningProjectPaths = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    /// <summary>Returns a handle that releases the project lock on disposal. Returns null if the project is busy.</summary>
    public IDisposable? TryAcquire(string projectPath) =>
        runningProjectPaths.TryAdd(projectPath, 0) ? new ProjectLock(this, projectPath) : null;

    private sealed class ProjectLock(ProjectAnalysisLocks owner, string projectPath) : IDisposable
    {
        public void Dispose() => owner.runningProjectPaths.TryRemove(projectPath, out _);
    }
}
