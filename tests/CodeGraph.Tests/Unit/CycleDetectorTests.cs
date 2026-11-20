using GraphEngine.Tests.TestSupport;
using GraphEngine.Code;

namespace GraphEngine.Tests.Unit.Code;

/// <summary>Checks cycle detection. A cycle is a dependency path that returns to its starting node.</summary>
[TestClass]
public class CycleDetectorTests
{
    [TestMethod]
    public void CycleDetector_NoCycle_ReturnsFalse()
    {
        var graph = TestGraphs.BuildSingleEdgeGraph();

        var detector = new CycleDetector<CodeNode>(graph);

        Assert.IsFalse(detector.DetectCycles());
    }

    [TestMethod]
    public void CycleDetector_WithCycle_ReturnsTrue()
    {
        var graph = TestGraphs.BuildTwoNodeCycleGraph();

        var detector = new CycleDetector<CodeNode>(graph);

        Assert.IsTrue(detector.DetectCycles());
    }

    [TestMethod]
    public void CycleDetector_IsReusable()
    {
        var detector = new CycleDetector<CodeNode>(TestGraphs.BuildTwoNodeCycleGraph());

        // Guards the state-clearing at the start of DetectCycles().
        Assert.IsTrue(detector.DetectCycles());
        Assert.IsTrue(detector.DetectCycles());
    }
}