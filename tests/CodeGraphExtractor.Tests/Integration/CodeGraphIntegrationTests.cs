using System.Text.Json;
using CodeGraphExtractor;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CodeGraphExtractor.Tests.Integration;

[TestClass]
public sealed class CodeGraphIntegrationTests
{
    [TestMethod]
    public void CodeGraphIntegration_DistinguishesEqualTypeNamesAcrossAssemblies()
    {
        var projectPath = Path.GetTempPath();
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path)).ToArray();
        var compilations = new[] { "First", "Second" }.Select(name => CSharpCompilation.Create(name,
            [CSharpSyntaxTree.ParseText("namespace Game { public class Same { } public class Consumer { private Same value; } }",
                path: Path.Combine(projectPath, "Assets", name + ".cs"))], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))).ToArray();
        var actual = RoslynCodeGraphBuilder.BuildCodeGraph(compilations, projectPath, CancellationToken.None);
        var expected = new ExpectedCodeGraph
        {
            Nodes =
            [
                new() { Id = "UnityAssembly:First::T:Game.Same", QualifiedName = "global::Game.Same", Kind = "Class" },
                new() { Id = "UnityAssembly:Second::T:Game.Same", QualifiedName = "global::Game.Same", Kind = "Class" },
                new() { Id = "UnityAssembly:First::T:Game.Consumer", QualifiedName = "global::Game.Consumer", Kind = "Class" },
                new() { Id = "UnityAssembly:Second::T:Game.Consumer", QualifiedName = "global::Game.Consumer", Kind = "Class" }
            ],
            Edges =
            [
                new() { Source = "UnityAssembly:First::T:Game.Consumer", Target = "UnityAssembly:First::T:Game.Same", Relationship = "ReferencesType" },
                new() { Source = "UnityAssembly:Second::T:Game.Consumer", Target = "UnityAssembly:Second::T:Game.Same", Relationship = "ReferencesType" }
            ]
        };
        var errors = ExpectedGraphComparer.Compare(actual, expected);
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors));
        Assert.IsNotEmpty(ExpectedGraphComparer.Compare(actual with { Nodes = actual.Nodes.Skip(1).ToArray() }, expected));
    }

    [TestMethod]
    public void CodeGraphIntegration_MatchesExpectedGraph()
    {
        var repositoryRoot = FindRepositoryRoot();

        var externalProjectPath =
            Environment.GetEnvironmentVariable(
                "CODE_GRAPH_PROJECT_PATH");

        var externalExpectedPath =
            Environment.GetEnvironmentVariable(
                "CODE_GRAPH_EXPECTED_PATH");

        // Either both external parameters are supplied or neither.
        if (string.IsNullOrWhiteSpace(externalProjectPath)
            != string.IsNullOrWhiteSpace(externalExpectedPath))
        {
            Assert.Fail(
                "External validation requires BOTH " +
                "CODE_GRAPH_PROJECT_PATH and " +
                "CODE_GRAPH_EXPECTED_PATH.");
        }

        var isExternalTest =
            !string.IsNullOrWhiteSpace(
                externalProjectPath);

        string projectPath;
        string expectedPath;
        string? temporaryProjectPath = null;

        if (isExternalTest)
        {
            // --------------------------------------------------------
            // REAL GAME MODE
            // --------------------------------------------------------

            projectPath =
                Path.GetFullPath(
                    externalProjectPath!);

            expectedPath =
                Path.GetFullPath(
                    externalExpectedPath!);

            ValidateUnityProject(projectPath);

            ValidateExistingManifest(projectPath);

            Console.WriteLine(
                "MODE: External real Unity project");
        }
        else
        {
            // --------------------------------------------------------
            // GITHUB ACTIONS / CONTROLLED FIXTURE MODE
            // --------------------------------------------------------

            var fixturePath = Path.Combine(
                repositoryRoot,
                "tests",
                "CodeGraphFixtures",
                "ControlledUnityProject");

            expectedPath = Path.Combine(
                fixturePath,
                "expected-code-graph.json");

            Assert.IsTrue(
                Directory.Exists(fixturePath),
                $"Controlled fixture not found: {fixturePath}");

            Assert.IsTrue(
                File.Exists(expectedPath),
                $"Controlled expected graph not found: {expectedPath}");

            // Copy fixture to a temporary directory so generating
            // Library/ and the manifest never dirties the repository.
            temporaryProjectPath =
                CreateTemporaryProjectCopy(
                    fixturePath);

            projectPath =
                temporaryProjectPath;

            ValidateUnityProject(projectPath);

            // CI does not need Unity installed.
            // Generate a portable test manifest using the same format
            // used by the existing extractor tests.
            GeneratePortableManifest(projectPath);

            Console.WriteLine(
                "MODE: Controlled CI fixture");
        }

        try
        {
            Console.WriteLine(
                $"Unity project: {projectPath}");

            Console.WriteLine(
                $"Expected graph: {expectedPath}");

            // --------------------------------------------------------
            // Run the real extractor implementation
            // --------------------------------------------------------

            var actualGraph =
                new UnityEditorCodeGraphExtractor()
                    .ExtractCodeGraph(projectPath);

            Console.WriteLine(
                $"Extractor result: " +
                $"{actualGraph.Nodes.Count} nodes, " +
                $"{actualGraph.Edges.Count} type edges, " +
                $"{actualGraph.FileEdges.Count} file edges.");

            // --------------------------------------------------------
            // Always save the actual JSON for inspection
            // --------------------------------------------------------

            var resultsDirectory = Path.Combine(
                repositoryRoot,
                "TestResults",
                "CodeGraph");

            Directory.CreateDirectory(
                resultsDirectory);

            var projectName =
                MakeSafeFileName(
                    new DirectoryInfo(
                        isExternalTest
                            ? Path.GetFullPath(
                                externalProjectPath!)
                            : Path.Combine(
                                repositoryRoot,
                                "ControlledUnityProject"))
                    .Name);

            var actualOutputPath = Path.Combine(
                resultsDirectory,
                $"{projectName}-actual.json");

            File.WriteAllText(
                actualOutputPath,
                CodeGraphJsonSerializer.SerializeCodeGraph(
                    actualGraph));

            Console.WriteLine(
                $"Actual graph written to: {actualOutputPath}");

            // --------------------------------------------------------
            // Load manually-written ground truth
            // --------------------------------------------------------

            var expectedGraph =
                ExpectedGraphComparer
                    .LoadExpectedGraph(
                        expectedPath);

            // --------------------------------------------------------
            // Compare expected vs actual
            // --------------------------------------------------------

            var errors =
                ExpectedGraphComparer.Compare(
                    actualGraph,
                    expectedGraph);

            if (errors.Count == 0)
            {
                Console.WriteLine();
                Console.WriteLine(
                    "PASS: actual graph matches expected graph.");

                return;
            }

            Console.WriteLine();
            Console.WriteLine(
                "FAIL: graph does not match expected result.");

            Assert.Fail(
                "Code Graph validation failed:\n\n"
                + string.Join(
                    "\n",
                    errors.Select(
                        error => $" - {error}")));
        }
        finally
        {
            if (temporaryProjectPath is not null
                && Directory.Exists(
                    temporaryProjectPath))
            {
                try
                {
                    Directory.Delete(
                        temporaryProjectPath,
                        recursive: true);
                }
                catch
                {
                    // Do not hide the actual test result because
                    // temporary cleanup failed.
                }
            }
        }
    }

    private static void ValidateUnityProject(
        string projectPath)
    {
        Assert.IsTrue(
            Directory.Exists(projectPath),
            $"Unity project directory not found: {projectPath}");

        var assetsPath =
            Path.Combine(
                projectPath,
                "Assets");

        Assert.IsTrue(
            Directory.Exists(assetsPath),
            $"Assets directory not found: {assetsPath}");

        var projectVersionPath =
            Path.Combine(
                projectPath,
                "ProjectSettings",
                "ProjectVersion.txt");

        Assert.IsTrue(
            File.Exists(projectVersionPath),
            $"ProjectSettings/ProjectVersion.txt not found: " +
            $"{projectVersionPath}");
    }

    private static void ValidateExistingManifest(
        string projectPath)
    {
        var manifestPath =
            UnityProjectPaths
                .GetCompilationManifestPath(projectPath);

        Assert.IsTrue(
            File.Exists(manifestPath),
            "Unity compilation manifest was not found.\n" +
            $"Expected location: {manifestPath}\n\n" +
            "Open the game in Unity, install the local " +
            "Capstone package, then use:\n" +
            "Tools > Code Graph > " +
            "Export Unity Compilation Manifest.");
    }

    private static string CreateTemporaryProjectCopy(
        string sourceDirectory)
    {
        var destination = Path.Combine(
            Path.GetTempPath(),
            "CodeGraphIntegrationTests",
            Guid.NewGuid().ToString("N"));

        CopyDirectory(
            sourceDirectory,
            destination);

        return destination;
    }

    private static void CopyDirectory(
        string sourceDirectory,
        string destinationDirectory)
    {
        Directory.CreateDirectory(
            destinationDirectory);

        foreach (var file in
                 Directory.GetFiles(sourceDirectory))
        {
            File.Copy(
                file,
                Path.Combine(
                    destinationDirectory,
                    Path.GetFileName(file)),
                overwrite: true);
        }

        foreach (var directory in
                 Directory.GetDirectories(
                     sourceDirectory))
        {
            CopyDirectory(
                directory,
                Path.Combine(
                    destinationDirectory,
                    Path.GetFileName(directory)));
        }
    }

    private static void GeneratePortableManifest(
        string projectPath)
    {
        var projectVersion =
            ReadUnityVersion(projectPath);

        var assetsPath =
            Path.Combine(
                projectPath,
                "Assets");

        var sourceFiles =
            Directory.GetFiles(
                    assetsPath,
                    "*.cs",
                    SearchOption.AllDirectories)
                .Select(path =>
                    Path.GetRelativePath(
                            projectPath,
                            path)
                        .Replace('\\', '/'))
                .OrderBy(
                    path => path,
                    StringComparer.Ordinal)
                .ToArray();

        Assert.IsNotEmpty(
            sourceFiles,
            "Controlled fixture contains no C# source files.");

        var trustedPlatformAssemblies =
            AppContext.GetData(
                "TRUSTED_PLATFORM_ASSEMBLIES")
            as string;

        Assert.IsFalse(
            string.IsNullOrWhiteSpace(
                trustedPlatformAssemblies),
            "TRUSTED_PLATFORM_ASSEMBLIES is unavailable.");

        var compiledAssemblyReferences =
            trustedPlatformAssemblies!
                .Split(
                    Path.PathSeparator,
                    StringSplitOptions
                        .RemoveEmptyEntries);

        var manifest = new
        {
            schemaVersion = 1,
            format =
                "unity-code-graph-compilation",

            projectRoot =
                Path.GetFullPath(projectPath),

            unityEditorVersion =
                projectVersion,

            assembliesType =
                "Editor",

            assemblies = new[]
            {
                new
                {
                    name =
                        "Assembly-CSharp",

                    languageVersion =
                        "10.0",

                    allowUnsafeCode =
                        false,

                    defines =
                        Array.Empty<string>(),

                    sourceFiles,

                    assemblyReferences =
                        Array.Empty<string>(),

                    compiledAssemblyReferences,

                    responseFiles =
                        Array.Empty<string>(),

                    additionalCompilerArguments =
                        Array.Empty<string>(),

                    roslynAnalyzerDllPaths =
                        Array.Empty<string>(),

                    roslynAdditionalFilePaths =
                        Array.Empty<string>(),

                    analyzerConfigPath =
                        ""
                }
            }
        };

        var manifestPath =
            UnityProjectPaths
                .GetCompilationManifestPath(projectPath);

        Directory.CreateDirectory(
            Path.GetDirectoryName(
                manifestPath)!);

        File.WriteAllText(
            manifestPath,
            JsonSerializer.Serialize(
                manifest,
                new JsonSerializerOptions
                {
                    WriteIndented = true
                }));

        Console.WriteLine(
            $"Portable CI manifest generated: {manifestPath}");
    }

    private static string ReadUnityVersion(
        string projectPath)
    {
        var projectVersionPath =
            Path.Combine(
                projectPath,
                "ProjectSettings",
                "ProjectVersion.txt");

        var versionLine =
            File.ReadLines(projectVersionPath)
                .FirstOrDefault(line =>
                    line.StartsWith(
                        "m_EditorVersion:",
                        StringComparison.Ordinal));

        if (versionLine is null)
        {
            throw new InvalidDataException(
                "ProjectVersion.txt does not contain " +
                "m_EditorVersion.");
        }

        return versionLine[
            "m_EditorVersion:".Length..]
            .Trim();
    }

    private static string FindRepositoryRoot()
    {
        var directory =
            new DirectoryInfo(
                AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(
                Path.Combine(
                    directory.FullName,
                    "GraphEngine.slnx")))
            {
                return directory.FullName;
            }

            directory =
                directory.Parent;
        }

        throw new DirectoryNotFoundException(
            "Could not find repository root " +
            "containing GraphEngine.slnx.");
    }

    private static string MakeSafeFileName(
        string value)
    {
        foreach (var invalidCharacter in
                 Path.GetInvalidFileNameChars())
        {
            value =
                value.Replace(
                    invalidCharacter,
                    '_');
        }

        return value;
    }
}
