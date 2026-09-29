using CodeGraphExtractor;

const string usageMessage =
    "Usage: CodeGraph.Cli --project <Unity project> --output <graph.json> [--unity-editor <executable>]";
if (args is ["--help"] or ["-h"])
{
    Console.WriteLine(usageMessage);
    return 0;
}

try
{
    var commandLineOptions = new Dictionary<string, string>(StringComparer.Ordinal);
    for (var index = 0; index < args.Length; index += 2)
    {
        if (index + 1 >= args.Length
            || args[index] is not ("--project" or "--output" or "--unity-editor")
            || args[index + 1].StartsWith("--", StringComparison.Ordinal)
            || !commandLineOptions.TryAdd(args[index], args[index + 1]))
            throw new ArgumentException(usageMessage);
    }
    if (!commandLineOptions.TryGetValue("--project", out var unityProjectPath)
        || !commandLineOptions.TryGetValue("--output", out var outputFilePath))
        throw new ArgumentException(usageMessage);

    if (commandLineOptions.TryGetValue("--unity-editor", out var unityEditorExecutablePath))
        await UnityEditorManifestProcessRunner.RefreshManifestAsync(
            Path.GetFullPath(unityProjectPath), unityEditorExecutablePath);
    var codeGraph = new UnityEditorCodeGraphExtractor().ExtractCodeGraph(unityProjectPath);
    await CodeGraphJsonSerializer.WriteCodeGraphToFileAsync(codeGraph, outputFilePath);
    Console.WriteLine($"Wrote {codeGraph.Nodes.Count} type nodes, "
        + $"{codeGraph.Edges.Count} type edges, and "
        + $"{codeGraph.FileEdges.Count} file edges to {outputFilePath}.");
    return 0;
}
catch (Exception exception) when (exception is ArgumentException or IOException or InvalidDataException
    or System.Text.Json.JsonException or UnauthorizedAccessException or NotSupportedException)
{
    Console.Error.WriteLine(exception.Message);
    return 1;
}
