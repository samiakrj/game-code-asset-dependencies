using AnalysisApi.Shared;
using CodeGraphExtractor;

namespace AnalysisApi.Unity;

/// <summary>
/// Prepares a graph set. Publishes the set through an atomic update of the current-directory pointer.
/// Keeps the current and the replaced set, so the two can be compared.
/// </summary>
internal sealed class UnityGraphFiles(string projectPath, string graphDirectoryPath, ILogger logger) : IDisposable
{
    private bool published;
    public string Id => Path.GetFileName(graphDirectoryPath);
    public string DirectoryPath => graphDirectoryPath;
    public string GetGraphFilePath(GraphFileKind kind) => GetGraphFilePath(graphDirectoryPath, kind);

    public static string GetPublishedDirectory(string projectPath)
    {
        var dataDirectory = UnityProjectPaths.GetDataDirectory(projectPath);
        var generation = ReadPublishedId(projectPath);
        if (generation is null) return dataDirectory; // Read outputs from earlier API versions too.
        if (!Guid.TryParseExact(generation, "N", out _))
            throw new InvalidDataException("The published graph directory is invalid. Run a new analysis.");
        var directory = GetGenerationDirectory(projectPath, generation);
        if (!Directory.Exists(directory))
            throw new InvalidDataException("The published graph directory is missing. Run a new analysis.");
        return directory;
    }

    /// <summary>Returns the published directory, or null when it is absent or invalid. Use for reuse decisions only.</summary>
    public static string? TryGetPublishedDirectory(string projectPath)
    {
        try { return ReadPublishedId(projectPath) is null ? null : GetPublishedDirectory(projectPath); }
        catch (InvalidDataException) { return null; }
    }

    public static string GetGenerationDirectory(string projectPath, string generation) =>
        Path.Combine(UnityProjectPaths.GetDataDirectory(projectPath), "graphs", generation);

    private static string GetPointerPath(string projectPath) =>
        Path.Combine(UnityProjectPaths.GetDataDirectory(projectPath), "current-graphs.txt");

    private static string? ReadPublishedId(string projectPath) =>
        File.Exists(GetPointerPath(projectPath)) ? File.ReadAllText(GetPointerPath(projectPath)).Trim() : null;

    /// <summary>Creates an empty set. Copies each published graph that this run does not create again.</summary>
    public static UnityGraphFiles CreatePending(string projectPath, bool createsAssetGraph, bool createsCodeGraph, ILogger logger)
    {
        var directory = GetGenerationDirectory(projectPath, Guid.NewGuid().ToString("N"));
        var pendingFiles = new UnityGraphFiles(projectPath, directory, logger);
        try
        {
            Directory.CreateDirectory(directory);
            if (!createsAssetGraph)
                pendingFiles.CopyPreviousGraph(GetPublishedDirectory(projectPath), GraphFileKind.AssetGraph);
            if (!createsCodeGraph)
                pendingFiles.CopyPreviousGraph(GetPublishedDirectory(projectPath), GraphFileKind.CodeGraph);
            // Edges are regenerated or absent; changing either graph invalidates the previous links.
            return pendingFiles;
        }
        catch
        {
            pendingFiles.Dispose();
            throw;
        }
    }

    private void CopyPreviousGraph(string previousDirectory, GraphFileKind kind)
    {
        var previousPath = GetGraphFilePath(previousDirectory, kind);
        if (File.Exists(previousPath)) File.Copy(previousPath, GetGraphFilePath(kind));
    }

    public void Publish(CancellationToken cancellationToken)
    {
        var pointerPath = GetPointerPath(projectPath);
        string? previousId = null;
        try { previousId = ReadPublishedId(projectPath); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { /* Publication fails below. */ }
        var temporaryPointerPath = pointerPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporaryPointerPath, Path.GetFileName(graphDirectoryPath));
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPointerPath, pointerPath, overwrite: true);
            published = true;
        }
        finally
        {
            if (File.Exists(temporaryPointerPath)) File.Delete(temporaryPointerPath);
        }
        DeleteOlderGenerations(previousId);
    }

    private void DeleteOlderGenerations(string? previousId)
    {
        try
        {
            foreach (var directory in Directory.EnumerateDirectories(Path.GetDirectoryName(graphDirectoryPath)!))
            {
                var generation = Path.GetFileName(directory);
                if (directory == graphDirectoryPath || generation == previousId || !Guid.TryParseExact(generation, "N", out _)) continue;
                DeleteGeneratedDirectory(directory);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Could not remove old graph directories.");
        }
    }

    private void DeleteGeneratedDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Could not remove graph directory {Directory}.", directory);
        }
    }

    public void Dispose()
    {
        if (!published) DeleteGeneratedDirectory(graphDirectoryPath);
    }

    public static string GetGraphFilePath(string directory, GraphFileKind kind) => Path.Combine(directory, kind switch
    {
        GraphFileKind.AssetGraph => "asset-graph.json",
        GraphFileKind.CodeGraph => "code-graph.json",
        GraphFileKind.CodeAssetEdges => "code-asset-edges.json",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    });
}
