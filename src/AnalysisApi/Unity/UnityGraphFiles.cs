using AnalysisApi.Shared;
using CodeGraphExtractor;

namespace AnalysisApi.Unity;

/// <summary>Prepares a graph set. Publishes the set through an atomic update of the current-directory pointer.</summary>
internal sealed class UnityGraphFiles(string projectPath, string graphDirectoryPath, ILogger logger) : IDisposable
{
    private bool published;
    public string GetGraphFilePath(GraphFileKind kind) => GetGraphFilePath(graphDirectoryPath, kind);

    public static string GetPublishedDirectory(string projectPath)
    {
        var dataDirectory = UnityProjectPaths.GetDataDirectory(projectPath);
        var pointerPath = Path.Combine(dataDirectory, "current-graphs.txt");
        if (!File.Exists(pointerPath)) return dataDirectory; // Read outputs from earlier API versions too.
        var generation = File.ReadAllText(pointerPath).Trim();
        if (!Guid.TryParseExact(generation, "N", out _))
            throw new InvalidDataException("The published graph directory is invalid. Run a new analysis.");
        var directory = Path.Combine(dataDirectory, "graphs", generation);
        if (!Directory.Exists(directory))
            throw new InvalidDataException("The published graph directory is missing. Run a new analysis.");
        return directory;
    }

    public static UnityGraphFiles CreatePending(string projectPath, UnityBatchExports exports, ILogger logger)
    {
        var directory = Path.Combine(UnityProjectPaths.GetDataDirectory(projectPath), "graphs", Guid.NewGuid().ToString("N"));
        var pendingFiles = new UnityGraphFiles(projectPath, directory, logger);
        try
        {
            Directory.CreateDirectory(directory);
            if (!exports.HasFlag(UnityBatchExports.AssetGraph))
                pendingFiles.CopyPreviousGraph(GetPublishedDirectory(projectPath), GraphFileKind.AssetGraph);
            if (!exports.HasFlag(UnityBatchExports.CompilationManifest))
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
        var pointerPath = Path.Combine(UnityProjectPaths.GetDataDirectory(projectPath), "current-graphs.txt");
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
        DeletePreviousGenerations();
    }

    private void DeletePreviousGenerations()
    {
        try
        {
            foreach (var directory in Directory.EnumerateDirectories(Path.GetDirectoryName(graphDirectoryPath)!))
            {
                if (directory == graphDirectoryPath || !Guid.TryParseExact(Path.GetFileName(directory), "N", out _)) continue;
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
