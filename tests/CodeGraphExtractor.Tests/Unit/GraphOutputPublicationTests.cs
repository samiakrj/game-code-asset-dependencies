namespace CodeGraphExtractor.Tests.Unit;

[TestClass]
public sealed class GraphOutputPublicationTests
{
    [TestMethod]
    public async Task RejectingAnEdgeDirectoryPreservesTheExistingCodeGraph()
    {
        var directory = Path.Combine(Path.GetTempPath(), "graph-output-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var codePath = Path.Combine(directory, "code.json");
        try
        {
            await File.WriteAllTextAsync(codePath, "original code");
            await Assert.ThrowsAsync<ArgumentException>(() => CodeGraphJsonSerializer.WriteCodeGraphWithAssetEdgesToFilesAsync(
                new CodeGraph(1, [], [], []), new CodeAssetEdgeDocument(1, [], []), codePath, directory));
            Assert.AreEqual("original code", await File.ReadAllTextAsync(codePath));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [TestMethod]
    public async Task FailingTheSecondReplacementRestoresThePreviousOutputPair()
    {
        if (!OperatingSystem.IsWindows()) Assert.Inconclusive("Windows sharing locks exercise replacement failure.");
        var directory = Path.Combine(Path.GetTempPath(), "graph-output-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var codePath = Path.Combine(directory, "code.json");
        var edgePath = Path.Combine(directory, "edges.json");
        try
        {
            await File.WriteAllTextAsync(codePath, "original code");
            await File.WriteAllTextAsync(edgePath, "original edges");
            using (var edgeLock = new FileStream(edgePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var error = await Assert.ThrowsAsync<Exception>(() => CodeGraphJsonSerializer.WriteCodeGraphWithAssetEdgesToFilesAsync(
                    new CodeGraph(1, [], [], []), new CodeAssetEdgeDocument(1, [], []), codePath, edgePath));
                Assert.IsTrue(error is IOException or UnauthorizedAccessException);
            }
            Assert.AreEqual("original code", await File.ReadAllTextAsync(codePath));
            Assert.AreEqual("original edges", await File.ReadAllTextAsync(edgePath));
            Assert.HasCount(2, Directory.GetFiles(directory));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
