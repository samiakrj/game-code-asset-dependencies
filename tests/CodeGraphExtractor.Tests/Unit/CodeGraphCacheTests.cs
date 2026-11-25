using Microsoft.CodeAnalysis.CSharp;

namespace CodeGraphExtractor.Tests.Unit;

[TestClass]
public sealed class CodeGraphCacheTests
{
    [TestMethod]
    public void Remove_DropsTheResultsOfOneProjectOnly()
    {
        var root = Path.Combine(Path.GetTempPath(), "CodeGraphCacheTests", Guid.NewGuid().ToString("N"));
        var removedProject = Path.Combine(root, "Removed");
        var keptProject = Path.Combine(root, "Kept");
        var compilation = CSharpCompilation.Create("Assembly-CSharp", [CSharpSyntaxTree.ParseText("public class Consumer { }")]);
        var cache = new CodeGraphCache();
        try
        {
            Directory.CreateDirectory(removedProject);
            Directory.CreateDirectory(keptProject);
            var removed = cache.GetResults([compilation], removedProject)[compilation];
            var kept = cache.GetResults([compilation], keptProject)[compilation];
            Assert.AreSame(removed, cache.GetResults([compilation], removedProject)[compilation], "Unchanged inputs reuse the entry.");

            cache.Remove(removedProject + Path.DirectorySeparatorChar);

            Assert.AreNotSame(removed, cache.GetResults([compilation], removedProject)[compilation]);
            Assert.AreSame(kept, cache.GetResults([compilation], keptProject)[compilation]);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }
}
