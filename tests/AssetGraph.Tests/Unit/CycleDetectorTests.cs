using GraphEngine.Tests.TestSupport;
using GraphEngine.Asset;

namespace GraphEngine.Tests.Unit.Asset;

/// <summary>
/// Tests for cycle detection, which guards against circular asset
/// dependencies (for example a prefab that references a script that loads the
/// prefab back).
/// </summary>
[TestClass]
public class CycleDetectorTests
{
    [TestMethod]
    public void CycleDetector_DeepChainAndLongCycle_DoNotUseTheCallStack()
    {
        var graph = new AssetGraph();
        for (var i = 0; i < 100_000; i++) graph.AddNode(new AssetNode { Id = i.ToString() });
        for (var i = 1; i < 100_000; i++) graph.AddEdge((i - 1).ToString(), i.ToString());
        var detector = new CycleDetector<AssetNode>(graph);
        Assert.IsFalse(detector.DetectCycles());
        Assert.HasCount(99_999, graph.GetTransitiveDependencies("0").ToList());
        graph.AddEdge("99999", "0");
        Assert.IsTrue(detector.DetectCycles());
        Assert.IsTrue(detector.DetectCycles());
    }

    [TestMethod]
    public void CycleDetector_NoCycle_ReturnsFalse()
    {
        var graph = TestGraphs.BuildSingleEdgeGraph();

        var detector = new CycleDetector<AssetNode>(graph);

        Assert.IsFalse(detector.DetectCycles());
    }

    [TestMethod]
    public void CycleDetector_WithCycle_ReturnsTrue()
    {
        var graph = TestGraphs.BuildTwoNodeCycleGraph();

        var detector = new CycleDetector<AssetNode>(graph);

        Assert.IsTrue(detector.DetectCycles());
    }

    [TestMethod]
    public void CycleDetector_IsReusable()
    {
        var detector = new CycleDetector<AssetNode>(TestGraphs.BuildTwoNodeCycleGraph());

        // Guards the state-clearing at the start of DetectCycles().
        Assert.IsTrue(detector.DetectCycles());
        Assert.IsTrue(detector.DetectCycles());
    }
}
