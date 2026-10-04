using System.Text.Json;
using CodeGraphExtractor;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using System.Text;

namespace CodeGraphExtractor.Tests.Unit;

[TestClass]
public sealed class UnityEditorCodeGraphExtractorTests
{
    [TestMethod]
    public void ExtractsFromExistingEditorManifest()
    {
        var unityProjectRootPath = CreateProject();
        try
        {
            var codeGraph = new UnityEditorCodeGraphExtractor().ExtractCodeGraph(unityProjectRootPath);
            Assert.HasCount(2, codeGraph.Nodes);
            var consumer = codeGraph.Nodes.Single(node => node.Name == "Consumer");
            var dependency = codeGraph.Nodes.Single(node => node.Name == "Dependency");
            Assert.IsTrue(codeGraph.Edges.Any(edge => edge.SourceNodeId == consumer.Id
                && edge.TargetNodeId == dependency.Id && edge.Relationship == CodeRelationships.ReferencesType));
            Assert.IsTrue(codeGraph.FileEdges.Any(edge => edge.SourceFilePath == "Assets/Consumer.cs"
                && edge.TargetFilePath == "Assets/Dependency.cs"));
            using var document = JsonDocument.Parse(CodeGraphJsonSerializer.SerializeCodeGraph(codeGraph));
            Assert.AreEqual(1, document.RootElement.GetProperty("schemaVersion").GetInt32());
        }
        finally
        {
            Directory.Delete(unityProjectRootPath, recursive: true);
        }
    }

    [TestMethod]
    public void RejectsUnsupportedCompilerArguments()
    {
        var unityProjectRootPath = CreateProject(["-define:DIFFERENT_COMPILATION"]);
        try
        {
            var exception = Assert.Throws<NotSupportedException>(
                () => new UnityEditorCodeGraphExtractor().ExtractCodeGraph(unityProjectRootPath));
            StringAssert.Contains(exception.Message, "Assembly-CSharp");
        }
        finally
        {
            Directory.Delete(unityProjectRootPath, recursive: true);
        }
    }

    [TestMethod]
    public void RunsSourceGeneratorsWithAdditionalFilesAndAnalyzerConfig()
    {
        var unityProjectRootPath = CreateProject(
            analyzerDllPaths: [typeof(ManifestInputGenerator).Assembly.Location],
            additionalFilePaths: ["Assets/GeneratorInput.txt"],
            analyzerConfigPath: "Assets/Generator.globalconfig",
            consumerSource: "public class Consumer { private GeneratedFromConfig value; }");
        try
        {
            File.WriteAllText(Path.Combine(unityProjectRootPath, "Assets", "GeneratorInput.txt"),
                "Dependency");
            File.WriteAllText(Path.Combine(unityProjectRootPath, "Assets", "Generator.globalconfig"),
                "is_global = true\nbuild_property.GeneratedTypeName = GeneratedFromConfig\n");
            var graph = new UnityEditorCodeGraphExtractor().ExtractCodeGraph(unityProjectRootPath);
            Assert.HasCount(2, graph.Nodes);
        }
        finally
        {
            Directory.Delete(unityProjectRootPath, recursive: true);
        }
    }

    [TestMethod]
    public void GenericTypeIdDoesNotDependOnTypeParameterName()
    {
        var unityProjectRootPath = CreateProject(
            consumerSource: "public class Consumer<T> { private Dependency dependency; }");
        try
        {
            var extractor = new UnityEditorCodeGraphExtractor();
            var firstNode = extractor.ExtractCodeGraph(unityProjectRootPath)
                .Nodes.Single(node => node.Name == "Consumer");
            File.WriteAllText(Path.Combine(unityProjectRootPath, "Assets", "Consumer.cs"),
                "public class Consumer<TItem> { private Dependency dependency; }");
            var renamedNode = extractor.ExtractCodeGraph(unityProjectRootPath)
                .Nodes.Single(node => node.Name == "Consumer");
            Assert.AreEqual(firstNode.Id, renamedNode.Id);
            Assert.AreNotEqual(firstNode.QualifiedName, renamedNode.QualifiedName);
        }
        finally
        {
            Directory.Delete(unityProjectRootPath, recursive: true);
        }
    }

    private static string CreateProject(
        string[]? extraArguments = null,
        string[]? analyzerDllPaths = null,
        string[]? additionalFilePaths = null,
        string analyzerConfigPath = "",
        string consumerSource = "public class Consumer { private Dependency dependency; }")
    {
        var unityProjectRootPath = Path.Combine(Path.GetTempPath(), "CodeGraphTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(unityProjectRootPath, "Assets"));
        Directory.CreateDirectory(Path.Combine(unityProjectRootPath, "ProjectSettings"));
        File.WriteAllText(Path.Combine(unityProjectRootPath, "ProjectSettings", "ProjectVersion.txt"),
            "m_EditorVersion: 2022.3.62f2");
        File.WriteAllText(Path.Combine(unityProjectRootPath, "Assets", "Dependency.cs"),
            "public class Dependency { }");
        File.WriteAllText(Path.Combine(unityProjectRootPath, "Assets", "Consumer.cs"),
            consumerSource);
        var manifest = new
        {
            schemaVersion = 1,
            format = "unity-code-graph-compilation",
            projectRoot = unityProjectRootPath,
            unityEditorVersion = "2022.3.62f2",
            assembliesType = "Editor",
            assemblies = new[]
            {
                new
                {
                    name = "Assembly-CSharp",
                    languageVersion = "10.0",
                    allowUnsafeCode = false,
                    defines = Array.Empty<string>(),
                    sourceFiles = new[] { "Assets/Consumer.cs", "Assets/Dependency.cs" },
                    assemblyReferences = Array.Empty<string>(),
                    compiledAssemblyReferences = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
                        .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries),
                    responseFiles = Array.Empty<string>(),
                    additionalCompilerArguments = extraArguments ?? Array.Empty<string>(),
                    roslynAnalyzerDllPaths = analyzerDllPaths ?? Array.Empty<string>(),
                    roslynAdditionalFilePaths = additionalFilePaths ?? Array.Empty<string>(),
                    analyzerConfigPath
                }
            }
        };
        var manifestPath = UnityEditorManifestProcessRunner.GetManifestPath(unityProjectRootPath);
        Directory.CreateDirectory(Path.GetDirectoryName(manifestPath)!);
        File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest));
        return unityProjectRootPath;
    }
}

#pragma warning disable RS1041, RS1036 // This generator is a test fixture loaded from the test assembly.
[Generator]
public sealed class ManifestInputGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        context.RegisterSourceOutput(
            context.AdditionalTextsProvider.Combine(context.AnalyzerConfigOptionsProvider),
            (sourceContext, inputs) =>
            {
                var additionalTypeName = inputs.Left.GetText(sourceContext.CancellationToken)!
                    .ToString().Trim();
                if (!inputs.Right.GlobalOptions.TryGetValue(
                        "build_property.GeneratedTypeName", out var generatedTypeName))
                    throw new InvalidOperationException("Generator config was not passed to Roslyn.");
                sourceContext.AddSource("ManifestInput.g.cs", SourceText.From(
                    $"public class {generatedTypeName} : {additionalTypeName} {{ }}", Encoding.UTF8));
            });
    }
}
#pragma warning restore RS1041, RS1036
