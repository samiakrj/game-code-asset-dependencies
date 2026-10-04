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
}
