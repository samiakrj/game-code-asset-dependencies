using AnalysisApi.Unity;

namespace AnalysisApi.Tests.TestSupport;

/// <summary>A disposable Unity project folder plus a fake Unity Hub folder containing its Editor version.</summary>
public sealed class TestUnityProject : IDisposable
{
    public const string UnityVersion = "2022.3.62f2";
    private readonly string rootDirectory = Path.Combine(Path.GetTempPath(), "AnalysisApiTests", Guid.NewGuid().ToString("N"));

    public TestUnityProject(bool installExporterPackage = true, bool installEditor = true)
    {
        ProjectPath = Path.Combine(rootDirectory, "Game");
        EditorSearchDirectory = Path.Combine(rootDirectory, "Editors");
        Directory.CreateDirectory(Path.Combine(ProjectPath, "Assets"));
        Directory.CreateDirectory(Path.Combine(ProjectPath, "ProjectSettings"));
        Directory.CreateDirectory(Path.Combine(ProjectPath, "Packages"));
        File.WriteAllText(Path.Combine(ProjectPath, "ProjectSettings", "ProjectVersion.txt"), $"m_EditorVersion: {UnityVersion}\n");
        File.WriteAllText(Path.Combine(ProjectPath, "Assets", "Consumer.cs"), "public class Consumer { private Dependency dependency; }");
        File.WriteAllText(Path.Combine(ProjectPath, "Assets", "Dependency.cs"), "public class Dependency { }");
        var packageDependency = installExporterPackage ? $"\"{UnityProjectAnalyzer.ExporterPackageName}\": \"file:../../unity/package\"" : "";
        File.WriteAllText(Path.Combine(ProjectPath, "Packages", "manifest.json"), $"{{ \"dependencies\": {{ {packageDependency} }} }}");
        Directory.CreateDirectory(EditorSearchDirectory);
        if (!installEditor) return;
        // Unity Hub layout: <root>/<version>/Editor/Unity.exe on Windows and Editor/Unity on Linux.
        var editorDirectory = Path.Combine(EditorSearchDirectory, UnityVersion, "Editor");
        Directory.CreateDirectory(editorDirectory);
        EditorExecutablePath = Path.Combine(editorDirectory, OperatingSystem.IsWindows() ? "Unity.exe" : "Unity");
        File.WriteAllText(EditorExecutablePath, "");
    }

    public string ProjectPath { get; }
    public string EditorSearchDirectory { get; }
    public string? EditorExecutablePath { get; }
    public string DataDirectory => Path.Combine(ProjectPath, "Library", "CodeGraphExtractor");

    public void Dispose()
    {
        if (!Directory.Exists(rootDirectory)) return;
        // Git writes read-only object files, and a recursive delete fails on them on Windows.
        foreach (var file in Directory.EnumerateFiles(rootDirectory, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(rootDirectory, recursive: true);
    }
}
