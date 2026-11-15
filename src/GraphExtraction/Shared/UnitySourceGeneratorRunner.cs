using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace CodeGraphExtractor;

internal static class UnitySourceGeneratorRunner
{
    internal static CSharpCompilation RunUnitySourceGenerators(
        CSharpCompilation compilation,
        IReadOnlyList<string> analyzerDllPaths,
        IReadOnlyList<string> additionalFilePaths,
        IReadOnlyList<string> analyzerConfigPaths,
        CancellationToken cancellationToken)
    {
        if (analyzerDllPaths.Count == 0) return compilation;

        using var assemblyLoader = new ProjectAnalyzerAssemblyLoader();
        var sourceGenerators = new List<ISourceGenerator>();
        foreach (var analyzerDllPath in analyzerDllPaths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(analyzerDllPath))
                throw new FileNotFoundException("Unity analyzer DLL is missing. Export the manifest again.",
                    analyzerDllPath);
            assemblyLoader.AddDependencyLocation(analyzerDllPath);
            var analyzerReference = new AnalyzerFileReference(analyzerDllPath, assemblyLoader);
            var loadFailures = new List<string>();
            analyzerReference.AnalyzerLoadFailed += (_, failure) => loadFailures.Add(failure.Message);
            sourceGenerators.AddRange(analyzerReference.GetGenerators(LanguageNames.CSharp));
            if (loadFailures.Count != 0)
                throw new InvalidOperationException(
                    $"Could not load Unity analyzer DLL '{analyzerDllPath}': {string.Join("; ", loadFailures)}");
        }
        if (sourceGenerators.Count == 0) return compilation;

        var additionalTexts = additionalFilePaths.Select(path =>
        {
            if (!File.Exists(path))
                throw new FileNotFoundException("Unity analyzer additional file is missing. Export again.", path);
            return (AdditionalText)new FileAdditionalText(path);
        }).ToArray();
        var analyzerConfigOptionsProvider = CreateAnalyzerConfigOptionsProvider(analyzerConfigPaths);
        var cSharpParseOptions = compilation.SyntaxTrees.FirstOrDefault()?.Options as CSharpParseOptions
            ?? CSharpParseOptions.Default;
        GeneratorDriver sourceGeneratorDriver = CSharpGeneratorDriver.Create(
            sourceGenerators, additionalTexts, cSharpParseOptions, analyzerConfigOptionsProvider);
        sourceGeneratorDriver = sourceGeneratorDriver.RunGeneratorsAndUpdateCompilation(
            compilation, out var updatedCompilation, out var sourceGeneratorDiagnostics, cancellationToken);
        var failedGenerators = sourceGeneratorDriver.GetRunResult().Results
            .Where(result => result.Exception is not null).ToArray();
        if (failedGenerators.Length != 0)
            throw new InvalidOperationException($"Unity source generators failed for '{compilation.AssemblyName}':"
                + Environment.NewLine + string.Join(Environment.NewLine, failedGenerators.Select(result =>
                    $"{result.Generator.GetType().AssemblyQualifiedName}: {result.Exception}")));
        var sourceGeneratorErrors = sourceGeneratorDiagnostics
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Take(10).ToArray();
        if (sourceGeneratorErrors.Length != 0)
            throw new InvalidOperationException($"Unity source generators failed for '{compilation.AssemblyName}':"
                + Environment.NewLine + string.Join(Environment.NewLine,
                    sourceGeneratorErrors.Select(error => error.ToString())));
        return (CSharpCompilation)updatedCompilation;
    }

    private static AnalyzerConfigOptionsProvider? CreateAnalyzerConfigOptionsProvider(
        IReadOnlyList<string> analyzerConfigPaths)
    {
        if (analyzerConfigPaths.Count == 0) return null;
        var analyzerConfigs = analyzerConfigPaths.Select(path =>
        {
            if (!File.Exists(path))
                throw new FileNotFoundException("Unity analyzer config is missing. Export the manifest again.", path);
            return AnalyzerConfig.Parse(File.ReadAllText(path), path);
        }).ToArray();
        return new ProjectAnalyzerConfigOptionsProvider(AnalyzerConfigSet.Create(analyzerConfigs));
    }

    private sealed class FileAdditionalText(string additionalFilePath) : AdditionalText
    {
        public override string Path => additionalFilePath;
        public override SourceText GetText(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return SourceText.From(File.ReadAllText(additionalFilePath));
        }
    }

    private sealed class ProjectAnalyzerConfigOptionsProvider(AnalyzerConfigSet configSet)
        : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions =>
            new ProjectAnalyzerConfigOptions(configSet.GlobalConfigOptions.AnalyzerOptions);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) =>
            GetOptionsForPath(tree.FilePath);

        public override AnalyzerConfigOptions GetOptions(AdditionalText text) =>
            GetOptionsForPath(text.Path);

        private AnalyzerConfigOptions GetOptionsForPath(string path) =>
            new ProjectAnalyzerConfigOptions(configSet.GetOptionsForSourcePath(path).AnalyzerOptions);
    }

    private sealed class ProjectAnalyzerConfigOptions(ImmutableDictionary<string, string> analyzerOptions)
        : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value) =>
            analyzerOptions.TryGetValue(key, out value!);
    }

    private sealed class ProjectAnalyzerAssemblyLoader() : AssemblyLoadContext(isCollectible: true), IAnalyzerAssemblyLoader, IDisposable
    {
        private readonly Dictionary<string, string> analyzerDependencyPaths =
            new(StringComparer.OrdinalIgnoreCase);

        public void AddDependencyLocation(string fullPath)
        {
            foreach (var dependencyPath in Directory.GetFiles(Path.GetDirectoryName(fullPath)!, "*.dll"))
                analyzerDependencyPaths.TryAdd(Path.GetFileNameWithoutExtension(dependencyPath), dependencyPath);
        }

        public Assembly LoadFromPath(string fullPath)
        {
            // Stream loading lets Unity rebuild DLLs before collection finishes unloading this context.
            using var stream = File.OpenRead(fullPath);
            return LoadFromStream(stream);
        }

        public void Dispose() => Unload();

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            foreach (var contract in new[] { typeof(Compilation).Assembly, typeof(CSharpCompilation).Assembly,
                typeof(ImmutableArray<>).Assembly, typeof(System.Reflection.Metadata.MetadataReader).Assembly })
                if (AssemblyName.ReferenceMatchesDefinition(assemblyName, contract.GetName())) return contract;
            return assemblyName.Name is not null
                && analyzerDependencyPaths.TryGetValue(assemblyName.Name, out var dependencyPath)
                ? LoadFromPath(dependencyPath)
                : null;
        }
    }
}
