using System.Text.Json;

namespace CodeGraphExtractor;

public static class CodeGraphJsonSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    public static string SerializeCodeGraph(CodeGraph codeGraph) => JsonSerializer.Serialize(codeGraph, Options) + "\n";

    public static Task WriteCodeGraphToFileAsync(
        CodeGraph codeGraph, string outputFilePath, CancellationToken cancellationToken = default)
    {
        var parentDirectory = Path.GetDirectoryName(Path.GetFullPath(outputFilePath))!;
        Directory.CreateDirectory(parentDirectory);
        return File.WriteAllTextAsync(outputFilePath, SerializeCodeGraph(codeGraph), cancellationToken);
    }
    public static string SerializeCodeAssetEdges(CodeAssetEdgeDocument codeAssetEdges) =>
        JsonSerializer.Serialize(codeAssetEdges, Options) + "\n";

    public static async Task WriteCodeAssetEdgesToFileAsync(
        CodeAssetEdgeDocument codeAssetEdges, string outputFilePath, CancellationToken cancellationToken = default)
    {
        var absoluteOutputPath = Path.GetFullPath(outputFilePath);
        var outputDirectory = Path.GetDirectoryName(absoluteOutputPath)!;
        Directory.CreateDirectory(outputDirectory);
        var temporaryOutputPath = Path.Combine(outputDirectory, $".{Path.GetFileName(absoluteOutputPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllTextAsync(temporaryOutputPath, SerializeCodeAssetEdges(codeAssetEdges), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryOutputPath, absoluteOutputPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryOutputPath)) File.Delete(temporaryOutputPath);
        }
    }
}
