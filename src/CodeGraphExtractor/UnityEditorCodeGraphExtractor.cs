using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CodeGraphExtractor;

public sealed class UnityEditorCodeGraphExtractor
{
    public CodeGraph ExtractCodeGraph(
        string unityProjectPath,
        CancellationToken cancellationToken = default)
    {
        var compilations = LoadProjectCompilations(unityProjectPath, cancellationToken);
        return RoslynCodeGraphBuilder.BuildCodeGraph(compilations, Path.GetFullPath(unityProjectPath), cancellationToken);
    }

    public (CodeGraph CodeGraph, CodeAssetEdgeDocument CodeAssetEdges) ExtractCodeGraphWithAssetEdges(
        string unityProjectPath, string assetGraphPath, CancellationToken cancellationToken = default)
    {
        var compilations = LoadProjectCompilations(unityProjectPath, cancellationToken);
        var projectRootPath = Path.GetFullPath(unityProjectPath);
        var codeGraph = RoslynCodeGraphBuilder.BuildCodeGraph(compilations, projectRootPath, cancellationToken);
        var assetEdges = CodeAssetEdgeExtractor.ExtractEdges(compilations, projectRootPath, assetGraphPath, codeGraph, cancellationToken);
        return (codeGraph, assetEdges);
    }

    private static IReadOnlyList<CSharpCompilation> LoadProjectCompilations(
        string unityProjectPath, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(unityProjectPath);
        var unityProjectRootPath = Path.GetFullPath(unityProjectPath);
        if (!File.Exists(Path.Combine(unityProjectRootPath, "ProjectSettings", "ProjectVersion.txt")))
        {
            throw new ArgumentException("The path must name a Unity project directory.", nameof(unityProjectPath));
        }

        var manifestPath = UnityEditorManifestProcessRunner.GetManifestPath(unityProjectRootPath);
        if (!File.Exists(manifestPath))
            throw new FileNotFoundException("Export the Unity Editor compilation manifest from Tools > Code Graph first, or pass --unity-editor to refresh it.", manifestPath);
        var compilations = UnityCompilationManifestLoader.LoadUnityCompilationAssemblies(
            manifestPath, unityProjectRootPath, cancellationToken);
        ThrowIfCompilationHasErrors(compilations, cancellationToken);
        return compilations;
    }

    internal static void ThrowIfCompilationHasErrors(
        IReadOnlyList<CSharpCompilation> compilations, CancellationToken cancellationToken)
    {
        var compilationErrors = compilations.SelectMany(compilation => compilation.GetDiagnostics(cancellationToken))
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Take(10).ToArray();
        if (compilationErrors.Length > 0)
        {
            throw new InvalidOperationException("Roslyn could not fully resolve the Unity project (up to 10 errors):"
                + Environment.NewLine + string.Join(Environment.NewLine, compilationErrors.Select(error => error.ToString())));
        }
    }
}
