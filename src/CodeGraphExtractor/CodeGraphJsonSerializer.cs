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
