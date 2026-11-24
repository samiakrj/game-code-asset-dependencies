using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CodeGraphExtractor.Tests.Unit;

[TestClass]
public sealed class ProjectFingerprintTests
{
    [TestMethod]
    public void Fingerprint_SeparatesCSharpContentsFromProjectStructure()
    {
        var root = Path.Combine(Path.GetTempPath(), "FingerprintTests", Guid.NewGuid().ToString("N"));
        var localPackage = Path.Combine(Path.GetDirectoryName(root)!, Path.GetFileName(root) + "-package");
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "Assets"));
            Directory.CreateDirectory(Path.Combine(root, "Packages"));
            Directory.CreateDirectory(Path.Combine(root, "ProjectSettings"));
            Directory.CreateDirectory(localPackage);
            File.WriteAllText(Path.Combine(root, "Assets", "Player.cs"), "class Player { }");
            File.WriteAllText(Path.Combine(root, "Assets", "Player.prefab"), "prefab");
            File.WriteAllText(Path.Combine(localPackage, "Tool.cs"), "class Tool { }");
            File.WriteAllText(Path.Combine(root, "Packages", "manifest.json"),
                $$"""{ "dependencies": { "com.example.tool": "file:../../{{Path.GetFileName(localPackage)}}" } }""");
            var original = ProjectFingerprint.Compute(root);

            Assert.AreEqual(original, ProjectFingerprint.Compute(root), "Unchanged files give the same fingerprint.");

            File.WriteAllText(Path.Combine(root, "Assets", "Player.cs"), "class Player { int health; }");
            var codeEdit = ProjectFingerprint.Compute(root);
            Assert.AreEqual(original.Structure, codeEdit.Structure);
            Assert.AreNotEqual(original.Code, codeEdit.Code);

            File.WriteAllText(Path.Combine(localPackage, "Tool.cs"), "class Tool { int version; }");
            var packageCodeEdit = ProjectFingerprint.Compute(root);
            Assert.AreEqual(codeEdit.Structure, packageCodeEdit.Structure);
            Assert.AreNotEqual(codeEdit.Code, packageCodeEdit.Code, "Local file: packages outside the project are included.");

            File.WriteAllText(Path.Combine(root, "Assets", "Hidden~"), "ignored");
            File.WriteAllText(Path.Combine(root, "Assets", ".hidden"), "ignored");
            Assert.AreEqual(packageCodeEdit, ProjectFingerprint.Compute(root), "Unity ignores these names.");

            File.WriteAllText(Path.Combine(root, "Assets", "Enemy.cs"), "class Enemy { }");
            Assert.AreNotEqual(packageCodeEdit.Structure, ProjectFingerprint.Compute(root).Structure, "A new C# file changes the file list.");

            var beforeAssetEdit = ProjectFingerprint.Compute(root);
            File.WriteAllText(Path.Combine(root, "Assets", "Player.prefab"), "changed prefab");
            Assert.AreNotEqual(beforeAssetEdit.Structure, ProjectFingerprint.Compute(root).Structure);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            if (Directory.Exists(localPackage)) Directory.Delete(localPackage, recursive: true);
        }
    }
}
