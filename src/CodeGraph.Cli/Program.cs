using CodeGraphExtractor;

const string usageMessage =
    "Usage: CodeGraph.Cli --project <Unity project> --output <graph.json> [--unity-editor <executable>] [--asset-graph <scan.json> --code-asset-output <edges.json>]";
if (args is ["--help"] or ["-h"])
{
    Console.WriteLine(usageMessage);
    return 0;
}

try
{
    var commandLineOptions = ParseCommandLineOptions(args);
    if (!commandLineOptions.TryGetValue("--project", out var unityProjectPath)
        || !commandLineOptions.TryGetValue("--output", out var outputFilePath))
        throw new ArgumentException(usageMessage);

    var exportAssetEdges = commandLineOptions.TryGetValue("--asset-graph", out var assetGraphPath);
    if (exportAssetEdges != commandLineOptions.TryGetValue("--code-asset-output", out var edgeOutputPath))
        throw new ArgumentException("Supply --asset-graph and --code-asset-output together.");
    if (exportAssetEdges) ValidateOutputPaths(outputFilePath, edgeOutputPath!, assetGraphPath!);

    if (commandLineOptions.TryGetValue("--unity-editor", out var unityEditorExecutablePath))
        await UnityEditorBatchRunner.RunBatchExportAsync(Path.GetFullPath(unityProjectPath), unityEditorExecutablePath,
            exportAssetEdges ? UnityBatchExports.CompilationManifest | UnityBatchExports.CodeAssetReferences : UnityBatchExports.CompilationManifest,
            assetGraphPath);
    var extractor = new UnityEditorCodeGraphExtractor();
    var extraction = exportAssetEdges
        ? extractor.ExtractCodeGraphWithAssetEdges(unityProjectPath, assetGraphPath!)
        : (extractor.ExtractCodeGraph(unityProjectPath), (CodeAssetEdgeDocument?)null);
    var (codeGraph, codeAssetEdges) = extraction;
    if (codeAssetEdges is null)
        await CodeGraphJsonSerializer.WriteCodeGraphToFileAsync(codeGraph, outputFilePath);
    else
        await CodeGraphJsonSerializer.WriteCodeGraphWithAssetEdgesToFilesAsync(codeGraph, codeAssetEdges, outputFilePath, edgeOutputPath!);
    Console.WriteLine($"Wrote {codeGraph.Nodes.Count} type nodes, "
        + $"{codeGraph.Edges.Count} type edges, and "
        + $"{codeGraph.FileEdges.Count} file edges to {outputFilePath}.");
    if (codeAssetEdges is not null)
    {
        Console.WriteLine($"Wrote {codeAssetEdges.Edges.Count} cross-graph edges and {codeAssetEdges.Diagnostics.Count} diagnostics to {edgeOutputPath}.");
    }
    return 0;
}
catch (Exception exception) when (exception is ArgumentException or IOException or InvalidDataException
    or System.Text.Json.JsonException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
{
    Console.Error.WriteLine(exception.Message);
    return 1;
}

static void ValidateOutputPaths(string codeOutputPath, string edgeOutputPath, string assetGraphPath)
{
    if (!File.Exists(assetGraphPath)) throw new FileNotFoundException("Asset graph input does not exist.", assetGraphPath);
    if (Directory.Exists(codeOutputPath) || Directory.Exists(edgeOutputPath))
        throw new ArgumentException("Graph output paths must name files, not directories.");
    var pathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    var fullPaths = new[] { codeOutputPath, edgeOutputPath, assetGraphPath }.Select(Path.GetFullPath).ToArray();
    if (fullPaths.Distinct(pathComparer).Count() != fullPaths.Length)
        throw new ArgumentException("Code graph, asset graph, and edge output paths must be different.");
}

static Dictionary<string, string> ParseCommandLineOptions(string[] commandLineArguments)
{
    var commandLineOptions = new Dictionary<string, string>(StringComparer.Ordinal);
    for (var argumentIndex = 0; argumentIndex < commandLineArguments.Length; argumentIndex += 2)
    {
        if (argumentIndex + 1 >= commandLineArguments.Length
            || commandLineArguments[argumentIndex] is not ("--project" or "--output" or "--unity-editor" or "--asset-graph" or "--code-asset-output")
            || commandLineArguments[argumentIndex + 1].StartsWith("--", StringComparison.Ordinal)
            || !commandLineOptions.TryAdd(commandLineArguments[argumentIndex], commandLineArguments[argumentIndex + 1]))
            throw new ArgumentException(usageMessage);
    }
    return commandLineOptions;
}
