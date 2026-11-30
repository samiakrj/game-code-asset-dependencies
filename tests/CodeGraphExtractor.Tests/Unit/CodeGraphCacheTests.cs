using Microsoft.CodeAnalysis.CSharp;

namespace CodeGraphExtractor.Tests.Unit;

[TestClass]
public sealed class CodeGraphCacheTests
{
    [TestMethod]
    public void GetResults_KeepsTheMostRecentProjectOnly()
    {
        var root = Path.Combine(Path.GetTempPath(), "CodeGraphCacheTests", Guid.NewGuid().ToString("N"));
        var first = Path.Combine(root, "First");
        var second = Path.Combine(root, "Second");
        var compilation = CSharpCompilation.Create("Assembly-CSharp", [CSharpSyntaxTree.ParseText("public class Consumer { }")]);
        var cache = new CodeGraphCache();
        try
        {
            Directory.CreateDirectory(first);
            Directory.CreateDirectory(second);
            var firstResults = cache.GetResults([compilation], first)[compilation];
            Assert.AreSame(firstResults, cache.GetResults([compilation], first)[compilation], "Unchanged inputs reuse the entry.");

            var secondResults = cache.GetResults([compilation], second)[compilation];

            Assert.AreSame(secondResults, cache.GetResults([compilation], second)[compilation]);
            Assert.AreNotSame(firstResults, cache.GetResults([compilation], first)[compilation], "A second project evicts the first.");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [TestMethod]
    public void Remove_DropsTheResultsOfTheProject()
    {
        var root = Path.Combine(Path.GetTempPath(), "CodeGraphCacheTests", Guid.NewGuid().ToString("N"));
        var compilation = CSharpCompilation.Create("Assembly-CSharp", [CSharpSyntaxTree.ParseText("public class Consumer { }")]);
        var cache = new CodeGraphCache();
        try
        {
            Directory.CreateDirectory(root);
            var results = cache.GetResults([compilation], root)[compilation];

            cache.Remove(root + Path.DirectorySeparatorChar);

            Assert.AreNotSame(results, cache.GetResults([compilation], root)[compilation]);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }
}
