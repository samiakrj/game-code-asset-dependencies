using System.Text.Json;
using System.Text.Json.Nodes;
using CodeGraphExtractor;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using System.Text;
using System.Security.Cryptography;

namespace CodeGraphExtractor.Tests.Unit;

[TestClass]
public sealed class UnityEditorCodeGraphExtractorTests
{
    [TestMethod]
    public void IncludesPackageCacheAndExternalPackageCodeWithStableAssetPaths()
    {
        var projectPath = CreateProject(consumerSource: "public class Consumer { private CachedDependency cached; private LocalDependency local; }");
        var externalPackage = Path.Combine(Path.GetTempPath(), "ExternalPackage-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(externalPackage);
        try
        {
            var cachedSource = Path.Combine(projectPath, "Library/PackageCache/com.example.cached@1.2.3/Runtime/CachedDependency.cs");
            Directory.CreateDirectory(Path.GetDirectoryName(cachedSource)!);
            File.WriteAllText(cachedSource, "public class CachedDependency { }");
            var localSource = Path.Combine(externalPackage, "LocalDependency.cs");
            File.WriteAllText(localSource, "public class LocalDependency { }");
            var manifestPath = UnityProjectPaths.GetCompilationManifestPath(projectPath);
            var manifest = JsonNode.Parse(File.ReadAllText(manifestPath))!;
            manifest["packages"] = new JsonArray(JsonSerializer.SerializeToNode(new { assetPath = "Packages/com.example.local", resolvedPath = externalPackage }));
            manifest["assemblies"]![0]!["sourceFiles"]!.AsArray().Add(cachedSource);
            manifest["assemblies"]![0]!["sourceFiles"]!.AsArray().Add("Packages/com.example.local/LocalDependency.cs");
            File.WriteAllText(manifestPath, manifest.ToJsonString());
            var graph = new UnityEditorCodeGraphExtractor().ExtractCodeGraph(projectPath);
            Assert.AreEqual("Packages/com.example.cached/Runtime/CachedDependency.cs", graph.Nodes.Single(node => node.Name == "CachedDependency").Declarations.Single().FilePath);
            Assert.AreEqual("Packages/com.example.local/LocalDependency.cs", graph.Nodes.Single(node => node.Name == "LocalDependency").Declarations.Single().FilePath);
            Assert.IsTrue(graph.FileEdges.Any(edge => edge.SourceFilePath == "Assets/Consumer.cs" && edge.TargetFilePath == "Packages/com.example.local/LocalDependency.cs"));
        }
        finally
        {
            Directory.Delete(projectPath, true);
            Directory.Delete(externalPackage, true);
        }
    }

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
    [DataRow("/nullable:enable")]
    [DataRow("# Compiler settings\n-NULLABLE:enable /NOWARN:0169 # Unused fields\n")]
    public void AcceptsResponseFilesWithoutChangingDependencies(string responseFileContents)
    {
        var unityProjectRootPath = CreateProject(responseFiles: ["Assets/csc.rsp"]);
        try
        {
            var responseFilePath = Path.Combine(unityProjectRootPath, "Assets", "csc.rsp");
            var manifestPath = UnityProjectPaths.GetCompilationManifestPath(unityProjectRootPath);
            var manifest = JsonNode.Parse(File.ReadAllText(manifestPath))!;
            manifest["assemblies"]![0]!["responseFiles"]![0] = responseFilePath;
            File.WriteAllText(manifestPath, manifest.ToJsonString());
            File.WriteAllText(responseFilePath, "");
            var extractor = new UnityEditorCodeGraphExtractor();
            var expectedGraph = CodeGraphJsonSerializer.SerializeCodeGraph(extractor.ExtractCodeGraph(unityProjectRootPath));
            File.WriteAllText(responseFilePath, responseFileContents);
            var actualGraph = CodeGraphJsonSerializer.SerializeCodeGraph(extractor.ExtractCodeGraph(unityProjectRootPath));
            Assert.AreEqual(expectedGraph, actualGraph);
        }
        finally
        {
            Directory.Delete(unityProjectRootPath, recursive: true);
        }
    }

    [TestMethod]
    public void CombinesManifestResponseFileAndAdditionalArgumentDefines()
    {
        var unityProjectRootPath = CreateProject(
            extraArguments: ["/define:EXTRA_DEFINE"],
            responseFiles: ["Assets/compiler options.rsp", "Assets/second.rsp"],
            consumerSource: """
                public class Consumer {
                #if UNITY_EDITOR && RESPONSE_DEFINE && NESTED_DEFINE && SECOND_DEFINE && EXTRA_DEFINE
                    private Dependency dependency;
                #else
                    private MissingType dependency;
                #endif
                }
                """);
        try
        {
            File.WriteAllText(Path.Combine(unityProjectRootPath, "Assets", "compiler options.rsp"),
                "/define:RESPONSE_DEFINE\n@\"Assets/nested options.rsp\"\n");
            File.WriteAllText(Path.Combine(unityProjectRootPath, "Assets", "nested options.rsp"),
                "/define:NESTED_DEFINE");
            File.WriteAllText(Path.Combine(unityProjectRootPath, "Assets", "second.rsp"),
                "/define:SECOND_DEFINE");
            var graph = new UnityEditorCodeGraphExtractor().ExtractCodeGraph(unityProjectRootPath);
            Assert.IsTrue(graph.FileEdges.Any(edge => edge.SourceFilePath == "Assets/Consumer.cs"
                && edge.TargetFilePath == "Assets/Dependency.cs"));
        }
        finally
        {
            Directory.Delete(unityProjectRootPath, recursive: true);
        }
    }

    [TestMethod]
    [DataRow("/langversion:12", "public class Consumer { private Dependency[] dependencies = [new Dependency()]; }")]
    [DataRow("/unsafe+", "public unsafe class Consumer { private int* pointer; private Dependency dependency; }")]
    public void AppliesResponseFileCompilerOptions(string option, string consumerSource)
    {
        var unityProjectRootPath = CreateProject(responseFiles: ["Assets/csc.rsp"], consumerSource: consumerSource);
        try
        {
            var responseFilePath = Path.Combine(unityProjectRootPath, "Assets", "csc.rsp");
            File.WriteAllText(responseFilePath, "");
            var extractor = new UnityEditorCodeGraphExtractor();
            Assert.Throws<InvalidOperationException>(() => extractor.ExtractCodeGraph(unityProjectRootPath));
            File.WriteAllText(responseFilePath, option);
            var graph = extractor.ExtractCodeGraph(unityProjectRootPath);
            Assert.HasCount(2, graph.Nodes);
        }
        finally
        {
            Directory.Delete(unityProjectRootPath, recursive: true);
        }
    }

    [TestMethod]
    public void AppliesNullableAndWarningSettings()
    {
        var unityProjectRootPath = CreateProject(
            responseFiles: ["Assets/csc.rsp"],
            consumerSource: "public class Consumer { public Dependency dependency = null; }");
        try
        {
            File.WriteAllText(Path.Combine(unityProjectRootPath, "Assets", "csc.rsp"),
                "/nullable:enable /warnaserror:CS8625");
            var exception = Assert.Throws<InvalidOperationException>(
                () => new UnityEditorCodeGraphExtractor().ExtractCodeGraph(unityProjectRootPath));
            StringAssert.Contains(exception.Message, "CS8625");
        }
        finally
        {
            Directory.Delete(unityProjectRootPath, recursive: true);
        }
    }

    [TestMethod]
    public void AppliesResponseFileSigningOptions()
    {
        var unityProjectRootPath = CreateProject(responseFiles: ["Assets/csc.rsp"]);
        try
        {
            File.WriteAllBytes(Path.Combine(unityProjectRootPath, "Assets", "public.snk"),
                typeof(object).Assembly.GetName().GetPublicKey()!);
            File.WriteAllText(Path.Combine(unityProjectRootPath, "Assets", "csc.rsp"),
                "/keyfile:Assets/public.snk /delaysign+");
            var graph = new UnityEditorCodeGraphExtractor().ExtractCodeGraph(unityProjectRootPath);
            Assert.HasCount(2, graph.Nodes);
            Assert.IsTrue(graph.FileEdges.Any(edge => edge.SourceFilePath == "Assets/Consumer.cs"
                && edge.TargetFilePath == "Assets/Dependency.cs"));
        }
        finally
        {
            Directory.Delete(unityProjectRootPath, recursive: true);
        }
    }

    [TestMethod]
    public void ResolvesResponseFileReferencesWithAliasesAndLibraryPaths()
    {
        var unityProjectRootPath = CreateProject(
            responseFiles: ["Assets/csc.rsp"],
            consumerSource: "extern alias External; public class Consumer : External::ReferencedType { private Dependency dependency; }");
        try
        {
            var referenceDirectory = Path.Combine(unityProjectRootPath, "Reference Libraries");
            Directory.CreateDirectory(referenceDirectory);
            var referenceCompilation = CSharpCompilation.Create("ReferencedLibrary",
                [CSharpSyntaxTree.ParseText("public class ReferencedType { }")],
                [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            var result = referenceCompilation.Emit(Path.Combine(referenceDirectory, "Referenced Library.dll"));
            Assert.IsTrue(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
            File.WriteAllText(Path.Combine(unityProjectRootPath, "Assets", "csc.rsp"),
                "/lib:\"Reference Libraries\" /reference:External=\"Referenced Library.dll\"");
            var graph = new UnityEditorCodeGraphExtractor().ExtractCodeGraph(unityProjectRootPath);
            Assert.HasCount(2, graph.Nodes);
        }
        finally
        {
            Directory.Delete(unityProjectRootPath, recursive: true);
        }
    }

    [TestMethod]
    public void IncludesSourceFilesFromResponseFiles()
    {
        var unityProjectRootPath = CreateProject(
            responseFiles: ["Assets/csc.rsp"],
            consumerSource: "public class Consumer { private ResponseDependency dependency; }");
        try
        {
            File.WriteAllText(Path.Combine(unityProjectRootPath, "Assets", "Response Dependency.cs"),
                "public class ResponseDependency { }");
            File.WriteAllText(Path.Combine(unityProjectRootPath, "Assets", "csc.rsp"),
                "\"Assets/Response Dependency.cs\"");
            var graph = new UnityEditorCodeGraphExtractor().ExtractCodeGraph(unityProjectRootPath);
            Assert.HasCount(3, graph.Nodes);
            Assert.IsTrue(graph.FileEdges.Any(edge => edge.SourceFilePath == "Assets/Consumer.cs"
                && edge.TargetFilePath == "Assets/Response Dependency.cs"));
        }
        finally
        {
            Directory.Delete(unityProjectRootPath, recursive: true);
        }
    }

    [TestMethod]
    [DataRow(false, "/unknown-option", "CS2007")]
    [DataRow(true, "/unknown-option", "CS2007")]
    [DataRow(true, "/nullable:invalid", "CS8636")]
    public void RejectsInvalidCompilerArguments(bool useResponseFile, string argument, string diagnosticId)
    {
        var unityProjectRootPath = CreateProject(
            extraArguments: useResponseFile ? [] : [argument],
            responseFiles: useResponseFile ? ["Assets/csc.rsp"] : []);
        try
        {
            if (useResponseFile)
                File.WriteAllText(Path.Combine(unityProjectRootPath, "Assets", "csc.rsp"), argument);
            var exception = Assert.Throws<InvalidDataException>(
                () => new UnityEditorCodeGraphExtractor().ExtractCodeGraph(unityProjectRootPath));
            StringAssert.Contains(exception.Message, "Assembly-CSharp");
            StringAssert.Contains(exception.Message, diagnosticId);
        }
        finally
        {
            Directory.Delete(unityProjectRootPath, recursive: true);
        }
    }

    [TestMethod]
    public void ReportsMissingResponseFileWithAssemblyAndPath()
    {
        var unityProjectRootPath = CreateProject(responseFiles: ["Assets/missing.rsp"]);
        try
        {
            var exception = Assert.Throws<InvalidDataException>(
                () => new UnityEditorCodeGraphExtractor().ExtractCodeGraph(unityProjectRootPath));
            StringAssert.Contains(exception.Message, "Assembly-CSharp");
            StringAssert.Contains(exception.Message, "missing.rsp");
        }
        finally
        {
            Directory.Delete(unityProjectRootPath, recursive: true);
        }
    }

    [TestMethod]
    public void ReportsMissingResponseFileReference()
    {
        var unityProjectRootPath = CreateProject(responseFiles: ["Assets/csc.rsp"]);
        try
        {
            File.WriteAllText(Path.Combine(unityProjectRootPath, "Assets", "csc.rsp"), "/reference:Missing.dll");
            var exception = Assert.Throws<FileNotFoundException>(
                () => new UnityEditorCodeGraphExtractor().ExtractCodeGraph(unityProjectRootPath));
            Assert.AreEqual("Missing.dll", exception.FileName);
        }
        finally
        {
            Directory.Delete(unityProjectRootPath, recursive: true);
        }
    }

    [TestMethod]
    public void RunsSourceGeneratorsFromResponseFiles()
    {
        var unityProjectRootPath = CreateProject(
            responseFiles: ["Assets/csc.rsp"],
            analyzerDllPaths: ["Assets/CodeGraphExtractor.Tests.dll"],
            additionalFilePaths: ["Assets/Generator Input.txt"],
            analyzerConfigPath: "Assets/Manifest.globalconfig",
            consumerSource: "public class Consumer { private GeneratedFromResponse value; }");
        try
        {
            File.Copy(typeof(ManifestInputGenerator).Assembly.Location,
                Path.Combine(unityProjectRootPath, "Assets", "CodeGraphExtractor.Tests.dll"));
            File.WriteAllText(Path.Combine(unityProjectRootPath, "Assets", "csc.rsp"),
                "/analyzer:Assets/CodeGraphExtractor.Tests.dll\n"
                + "/additionalfile:\"Assets/Generator Input.txt\"\n"
                + "/analyzerconfig:Assets/Manifest.globalconfig\n"
                + "/analyzerconfig:Assets/Response.globalconfig\n");
            File.WriteAllText(Path.Combine(unityProjectRootPath, "Assets", "Generator Input.txt"), "Dependency");
            File.WriteAllText(Path.Combine(unityProjectRootPath, "Assets", "Manifest.globalconfig"),
                "is_global = true\nglobal_level = 1\nbuild_property.GeneratedTypeName = GeneratedFromManifest\n");
            File.WriteAllText(Path.Combine(unityProjectRootPath, "Assets", "Response.globalconfig"),
                "is_global = true\nglobal_level = 2\nbuild_property.GeneratedTypeName = GeneratedFromResponse\n");
            var graph = new UnityEditorCodeGraphExtractor().ExtractCodeGraph(unityProjectRootPath);
            Assert.HasCount(3, graph.Nodes);
            Assert.IsTrue(graph.Nodes.Single(node => node.Name == "GeneratedFromResponse").Declarations.Single().FilePath.StartsWith("Generated/", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(unityProjectRootPath, recursive: true);
        }
    }

    [TestMethod]
    [DataRow("Initialize", true)]
    [DataRow("Execute", true)]
    [DataRow("Warning", false)]
    public void ChecksGeneratorFailuresWithoutRejectingOrdinaryWarnings(string stage, bool shouldFail)
    {
        var projectPath = CreateProject(analyzerDllPaths: ["Generator.dll"]);
        try
        {
            EmitAssembly(Path.Combine(projectPath, "Generator.dll"), $$"""
                using System;
                using Microsoft.CodeAnalysis;
                [Generator]
                public sealed class TestGenerator : ISourceGenerator {
                    public void Initialize(GeneratorInitializationContext context) {
                        {{(stage == "Initialize" ? "throw new InvalidOperationException(\"initialization failed\");" : "")}}
                    }
                    public void Execute(GeneratorExecutionContext context) {
                        {{(stage == "Execute" ? "throw new InvalidOperationException(\"execution failed\");" : "" )}}
                        context.ReportDiagnostic(Diagnostic.Create(new DiagnosticDescriptor(
                            "TEST001", "Warning", "Ordinary warning", "Test", DiagnosticSeverity.Warning, true), Location.None));
                        context.AddSource("Marker.g.cs", "public class GeneratedMarker { }");
                    }
                }
                """);
            var extractor = new UnityEditorCodeGraphExtractor();
            if (shouldFail)
            {
                var exception = Assert.Throws<InvalidOperationException>(() => extractor.ExtractCodeGraph(projectPath));
                StringAssert.Contains(exception.Message, "TestGenerator");
                StringAssert.Contains(exception.Message, "Assembly-CSharp");
            }
            else Assert.IsTrue(extractor.ExtractCodeGraph(projectPath).Nodes.Any(node => node.Name == "GeneratedMarker"));
        }
        finally { Directory.Delete(projectPath, recursive: true); }
    }

    [TestMethod]
    public async Task ReloadsGeneratorsAndPrivateDependenciesWithoutCrossProjectReuseOrFileLocks()
    {
        var projects = new[] { CreateProject(analyzerDllPaths: ["Generator.dll"]), CreateProject(analyzerDllPaths: ["Generator.dll"]) };
        try
        {
            void BuildGenerator(string project, string marker)
            {
                File.Copy(typeof(System.Collections.Immutable.ImmutableArray<>).Assembly.Location,
                    Path.Combine(project, "System.Collections.Immutable.dll"), overwrite: true);
                File.Copy(typeof(System.Reflection.Metadata.MetadataReader).Assembly.Location,
                    Path.Combine(project, "System.Reflection.Metadata.dll"), overwrite: true);
                var helperPath = Path.Combine(project, "GeneratorHelper.dll");
                EmitAssembly(helperPath, $$"""
                    public static class GeneratorHelper { public static string Source => "public class {{marker}} { }"; }
                    """);
                EmitAssembly(Path.Combine(project, "Generator.dll"), """
                    using Microsoft.CodeAnalysis;
                    using System.Linq;
                    [Generator]
                    public sealed class ReloadableGenerator : ISourceGenerator {
                        public void Initialize(GeneratorInitializationContext context) { }
                        public void Execute(GeneratorExecutionContext context) {
                            var reference = (PortableExecutableReference)context.Compilation.References.First();
                            var reader = ((AssemblyMetadata)reference.GetMetadata()).GetModules()[0].GetMetadataReader();
                            context.AddSource("Marker.g.cs", GeneratorHelper.Source + " // " + reader.MetadataVersion
                                + " diagnostics: " + context.Compilation.GetDiagnostics().Length);
                        }
                    }
                    """, helperPath);
            }
            void CheckMarker(string project, string expected)
            {
                var graph = new UnityEditorCodeGraphExtractor().ExtractCodeGraph(project);
                Assert.HasCount(3, graph.Nodes);
                Assert.IsTrue(graph.Nodes.Any(node => node.Name == expected));
            }
            BuildGenerator(projects[0], "FirstMarker");
            BuildGenerator(projects[1], "SecondMarker");
            CheckMarker(projects[0], "FirstMarker");
            CheckMarker(projects[1], "SecondMarker");
            BuildGenerator(projects[0], "UpdatedMarker");
            await Task.WhenAll(Task.Run(() => CheckMarker(projects[0], "UpdatedMarker")),
                Task.Run(() => CheckMarker(projects[1], "SecondMarker")));
            BuildGenerator(projects[0], "RebuiltMarker");
            CheckMarker(projects[0], "RebuiltMarker");
        }
        finally { foreach (var project in projects) Directory.Delete(project, recursive: true); }
    }

    [TestMethod]
    public void RejectsFailedGeneratorWithoutHandwrittenReferencesToItsOutput()
    {
        var projectPath = CreateProject(
            analyzerDllPaths: [typeof(ManifestInputGenerator).Assembly.Location],
            additionalFilePaths: ["Assets/GeneratorInput.txt"]);
        try
        {
            File.WriteAllText(Path.Combine(projectPath, "Assets/GeneratorInput.txt"), "Dependency");
            var exception = Assert.Throws<InvalidOperationException>(() =>
                new UnityEditorCodeGraphExtractor().ExtractCodeGraph(projectPath));
            StringAssert.Contains(exception.Message, "Assembly-CSharp");
            StringAssert.Contains(exception.Message, "Generator config was not passed to Roslyn");
        }
        finally { Directory.Delete(projectPath, recursive: true); }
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
            Assert.HasCount(3, graph.Nodes);
            Assert.IsTrue(graph.Nodes.Single(node => node.Name == "GeneratedFromConfig").Declarations.Single().FilePath.StartsWith("Generated/", StringComparison.Ordinal));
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

    [TestMethod]
    public void CacheReusesUnchangedAssembliesAndRebuildsEditedOnes()
    {
        // Consumer lives in Assembly-CSharp and references Lib. An edit to Lib alone must also refresh Assembly-CSharp.
        var unityProjectRootPath = CreateProject(consumerSource: "public class Consumer { void M() { Dependency.Make().Run(); } }");
        try
        {
            File.WriteAllText(Path.Combine(unityProjectRootPath, "Assets", "Dependency.cs"),
                "public class Dependency { public static Dependency Make() => null; public void Run() { } } public class Other { public void Run() { } }");
            var manifestPath = UnityProjectPaths.GetCompilationManifestPath(unityProjectRootPath);
            var manifest = JsonNode.Parse(File.ReadAllText(manifestPath))!;
            var consumerAssembly = manifest["assemblies"]![0]!;
            var library = consumerAssembly.DeepClone();
            library["name"] = "Lib";
            library["sourceFiles"] = new JsonArray("Assets/Dependency.cs");
            consumerAssembly["sourceFiles"] = new JsonArray("Assets/Consumer.cs");
            consumerAssembly["assemblyReferences"] = new JsonArray("Lib");
            manifest["assemblies"] = new JsonArray(library, consumerAssembly.DeepClone());
            File.WriteAllText(manifestPath, manifest.ToJsonString());

            var cached = new UnityEditorCodeGraphExtractor { Cache = new CodeGraphCache() };
            string Extract(UnityEditorCodeGraphExtractor extractor) =>
                CodeGraphJsonSerializer.SerializeCodeGraph(extractor.ExtractCodeGraph(unityProjectRootPath));
            var first = Extract(cached);
            Assert.AreEqual(first, Extract(cached));
            File.WriteAllText(Path.Combine(unityProjectRootPath, "Assets", "Dependency.cs"),
                "public class Dependency { public static Other Make() => null; public void Run() { } } public class Other { public void Run() { } }");
            var edited = Extract(cached);
            Assert.AreEqual(Extract(new UnityEditorCodeGraphExtractor()), edited);
            Assert.IsTrue(cached.ExtractCodeGraph(unityProjectRootPath).Edges.Any(edge =>
                edge.SourceNodeId.EndsWith("T:Consumer", StringComparison.Ordinal) && edge.TargetNodeId.EndsWith("T:Other", StringComparison.Ordinal)));
        }
        finally
        {
            Directory.Delete(unityProjectRootPath, recursive: true);
        }
    }

    [TestMethod]
    public void StaticExtractionIgnoresOldRuntimeCaptureFiles()
    {
        var projectPath = CreateProject();
        try
        {
            var assetGraphPath = Path.Combine(UnityProjectPaths.GetDataDirectory(projectPath), "assets.json");
            File.WriteAllText(assetGraphPath, "{\"items\":[]}");
            File.WriteAllText(UnityProjectPaths.GetCodeAssetReferencesPath(projectPath), JsonSerializer.Serialize(new
            {
                schemaVersion = 2, projectRoot = projectPath,
                assetGraphSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(assetGraphPath))).ToLowerInvariant(),
                assetTypes = Array.Empty<object>(), scriptReferences = Array.Empty<object>(),
                serializedReferences = Array.Empty<object>(), diagnostics = Array.Empty<object>()
            }));
            File.WriteAllText(Path.Combine(UnityProjectPaths.GetDataDirectory(projectPath), "runtime-code-asset-references.json"), "{invalid");

            var result = new UnityEditorCodeGraphExtractor().ExtractCodeGraphWithAssetEdges(projectPath, assetGraphPath);

            Assert.IsEmpty(result.CodeAssetEdges.Edges);
            Assert.IsEmpty(result.CodeAssetEdges.Diagnostics);
        }
        finally { Directory.Delete(projectPath, recursive: true); }
    }

    private static void EmitAssembly(string path, string source, params string[] references)
    {
        var referencePaths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Concat([typeof(ISourceGenerator).Assembly.Location, typeof(CSharpCompilation).Assembly.Location])
            .Concat(references).Distinct(StringComparer.OrdinalIgnoreCase);
        var compilation = CSharpCompilation.Create(Path.GetFileNameWithoutExtension(path),
            [CSharpSyntaxTree.ParseText(source)], referencePaths.Select(file => MetadataReference.CreateFromFile(file)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var result = compilation.Emit(path);
        Assert.IsTrue(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
    }

    private static string CreateProject(
        string[]? extraArguments = null,
        string[]? analyzerDllPaths = null,
        string[]? additionalFilePaths = null,
        string analyzerConfigPath = "",
        string consumerSource = "public class Consumer { private Dependency dependency; }",
        string[]? responseFiles = null)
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
                    defines = new[] { "UNITY_EDITOR" },
                    sourceFiles = new[] { "Assets/Consumer.cs", "Assets/Dependency.cs" },
                    assemblyReferences = Array.Empty<string>(),
                    compiledAssemblyReferences = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
                        .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries),
                    responseFiles = responseFiles ?? Array.Empty<string>(),
                    additionalCompilerArguments = extraArguments ?? Array.Empty<string>(),
                    roslynAnalyzerDllPaths = analyzerDllPaths ?? Array.Empty<string>(),
                    roslynAdditionalFilePaths = additionalFilePaths ?? Array.Empty<string>(),
                    analyzerConfigPath
                }
            }
        };
        var manifestPath = UnityProjectPaths.GetCompilationManifestPath(unityProjectRootPath);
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
