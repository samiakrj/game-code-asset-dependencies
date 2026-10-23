using System.Collections.Concurrent;

namespace AnalysisApi.Shared;

/// <summary>Allows one extraction per project at a time: editors cannot open a project twice, and outputs would collide.</summary>
public sealed class ProjectAnalysisLocks
{
    private readonly ConcurrentDictionary<string, byte> runningProjectPaths = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    /// <summary>Returns a handle that releases the project when disposed, or null when the project is busy.</summary>
    public IDisposable? TryAcquire(string projectPath) =>
        runningProjectPaths.TryAdd(projectPath, 0) ? new ProjectLock(this, projectPath) : null;

    private sealed class ProjectLock(ProjectAnalysisLocks owner, string projectPath) : IDisposable
    {
        public void Dispose() => owner.runningProjectPaths.TryRemove(projectPath, out _);
    }
}
