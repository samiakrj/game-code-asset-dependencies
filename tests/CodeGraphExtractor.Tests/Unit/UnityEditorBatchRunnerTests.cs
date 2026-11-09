namespace CodeGraphExtractor.Tests.Unit;

[TestClass]
public sealed class UnityEditorBatchRunnerTests
{
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ReadsCompilerFailuresWhileTheLogIsOpenAndDoesNotMaskExclusiveLocks(bool allowsReaders)
    {
        var logPath = Path.Combine(Path.GetTempPath(), "unity-batch-log-" + Guid.NewGuid().ToString("N") + ".log");
        try
        {
            File.WriteAllText(logPath, "-executeMethod\nAssets/Script.cs(1,1): error CS0117: Missing method.\n");
            using var writer = new FileStream(logPath, FileMode.Open, FileAccess.Write, allowsReaders ? FileShare.ReadWrite : FileShare.None);
            var summary = UnityEditorBatchRunner.ReadLogFailureSummary(logPath);
            if (!allowsReaders) { Assert.AreEqual("", summary); return; }
            StringAssert.Contains(summary, "error CS0117");
            Assert.IsFalse(summary.Contains("-executeMethod", StringComparison.Ordinal));
        }
        finally { File.Delete(logPath); }
    }
}
