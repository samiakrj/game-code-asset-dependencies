using System.Text.Json;

namespace CodeGraphExtractor;

public static class CodeGraphJsonSerializer
{
    // Absent optional values are omitted. Code-graph records have no optional values, so its JSON is unaffected.
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true
    };

    public static string SerializeCodeGraph(CodeGraph codeGraph) => JsonSerializer.Serialize(codeGraph, Options) + "\n";

    public static string SerializeCodeAssetEdges(CodeAssetEdgeDocument codeAssetEdges) =>
        JsonSerializer.Serialize(codeAssetEdges, Options) + "\n";

    public static Task WriteCodeGraphToFileAsync(
        CodeGraph codeGraph, string outputFilePath, CancellationToken cancellationToken = default) =>
        WriteFileReplacingOnSuccessAsync(SerializeCodeGraph(codeGraph), outputFilePath, cancellationToken);

    public static Task WriteCodeAssetEdgesToFileAsync(
        CodeAssetEdgeDocument codeAssetEdges, string outputFilePath, CancellationToken cancellationToken = default) =>
        WriteFileReplacingOnSuccessAsync(SerializeCodeAssetEdges(codeAssetEdges), outputFilePath, cancellationToken);

    public static async Task WriteCodeGraphWithAssetEdgesToFilesAsync(CodeGraph codeGraph, CodeAssetEdgeDocument edges,
        string codePath, string edgePath, CancellationToken cancellationToken = default)
    {
        var pathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        if (pathComparer.Equals(Path.GetFullPath(codePath), Path.GetFullPath(edgePath)))
            throw new ArgumentException("Code and edge output paths must differ.");
        if (Directory.Exists(codePath) || Directory.Exists(edgePath))
            throw new ArgumentException("Graph output paths must name files, not directories.");
        var outputs = new[] { CreateStagedOutput(codePath, SerializeCodeGraph(codeGraph)), CreateStagedOutput(edgePath, SerializeCodeAssetEdges(edges)) };
        var retainBackups = false;
        try
        {
            foreach (var output in outputs)
            {
                await File.WriteAllTextAsync(output.TemporaryPath, output.Contents, cancellationToken);
                if (File.Exists(output.OutputPath)) File.Copy(output.OutputPath, output.BackupPath);
            }
            cancellationToken.ThrowIfCancellationRequested();
            PublishStagedOutputs(outputs, ref retainBackups);
        }
        finally
        {
            foreach (var output in outputs)
            {
                DeleteTemporaryOutput(output.TemporaryPath);
                if (!retainBackups) DeleteTemporaryOutput(output.BackupPath);
            }
        }
    }

    private static StagedOutput CreateStagedOutput(string outputPath, string contents)
    {
        var fullPath = Path.GetFullPath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        var temporaryPath = Path.Combine(Path.GetDirectoryName(fullPath)!, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        return new StagedOutput(fullPath, temporaryPath, temporaryPath + ".previous", contents);
    }

    private static void PublishStagedOutputs(IReadOnlyList<StagedOutput> outputs, ref bool retainBackups)
    {
        var publishedCount = 0;
        try
        {
            foreach (var output in outputs)
            {
                File.Move(output.TemporaryPath, output.OutputPath, overwrite: true);
                publishedCount++;
            }
        }
        catch (Exception publicationError)
        {
            try
            {
                foreach (var output in outputs.Take(publishedCount).Reverse())
                {
                    if (File.Exists(output.BackupPath)) File.Move(output.BackupPath, output.OutputPath, overwrite: true);
                    else File.Delete(output.OutputPath);
                }
            }
            catch (Exception recoveryError)
            {
                retainBackups = true;
                throw new IOException("Graph publication and recovery failed. Original files remain at: "
                    + string.Join(", ", outputs.Select(output => output.BackupPath).Where(File.Exists)),
                    new AggregateException(publicationError, recoveryError));
            }
            throw;
        }
    }

    private static void DeleteTemporaryOutput(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        // A leftover temporary file must not hide a publication or recovery failure.
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    private sealed record StagedOutput(string OutputPath, string TemporaryPath, string BackupPath, string Contents);

    // A cancelled or failed write leaves the previous output file unchanged.
    private static async Task WriteFileReplacingOnSuccessAsync(string contents, string outputFilePath, CancellationToken cancellationToken)
    {
        var absoluteOutputPath = Path.GetFullPath(outputFilePath);
        var outputDirectory = Path.GetDirectoryName(absoluteOutputPath)!;
        Directory.CreateDirectory(outputDirectory);
        var temporaryOutputPath = Path.Combine(outputDirectory, $".{Path.GetFileName(absoluteOutputPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllTextAsync(temporaryOutputPath, contents, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryOutputPath, absoluteOutputPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryOutputPath)) File.Delete(temporaryOutputPath);
        }
    }
}
