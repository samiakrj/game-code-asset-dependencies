using DependencyExplorer.Core;
using DependencyExplorer.Desktop.Renderer;

internal static class RendererSmokeTests
{
    internal static async Task RunAsync(GraphRenderer renderer)
    {
        var small = new GraphViewModel(
            [new("root", "Root", "selected"), new("dep", "Dependency", "dependency")],
            [new("root", "dep")], "root", 0, 0);
        var expanded = new GraphViewModel(
            small.Nodes.Concat(Enumerable.Range(0, 24).Select(i => new ViewNode($"extra{i}", $"Extra {i}", "transitive"))).ToArray(),
            small.Edges.Concat(Enumerable.Range(0, 24).Select(i => new ViewEdge("dep", $"extra{i}"))).ToArray(), "root", 0, 0);

        await renderer.LoadGraphAsync(small);
        await renderer.InvokeScript("window.smallZoom = cy.zoom()");
        await renderer.LoadGraphAsync(expanded);
        await CheckAsync(renderer, "cy.zoom() < window.smallZoom", "Expansion should zoom out");
        await renderer.LoadGraphAsync(small);
        await CheckAsync(renderer, "Math.abs(cy.zoom() - window.smallZoom) < 0.001", "Contraction should restore the small graph's readable scale");
        await CheckFittedAsync(renderer);

        await renderer.InvokeScript("cy.zoom(0.35); cy.pan({x: 81, y: 47}); window.manualViewport = JSON.stringify({zoom:cy.zoom(),pan:cy.pan()})");
        // Ordering and omission counters do not change the visible dataset.
        await renderer.LoadGraphAsync(small with { Nodes = small.Nodes.Reverse().ToArray(), OmittedNodes = 10 });
        await CheckAsync(renderer, "JSON.stringify({zoom:cy.zoom(),pan:cy.pan()}) === window.manualViewport", "Unchanged dataset must preserve manual zoom/pan");
        await Task.Delay(200);
        await CheckAsync(renderer, "JSON.stringify({zoom:cy.zoom(),pan:cy.pan()}) === window.manualViewport", "No delayed auto-fit on unchanged data");
        await renderer.FitAsync();
        await CheckFittedAsync(renderer);

        await renderer.InvokeScript("cy.zoom(0.2); cy.pan({x:900,y:900})");
        await renderer.LoadGraphAsync(small with { SelectedNodeId = "dep", Nodes = [new("root", "Root", "dependent"), new("dep", "Dependency", "selected")] });
        await CheckFittedAsync(renderer);
        await renderer.InvokeScript("cy.zoom(0.2); cy.pan({x:900,y:900})");
        await renderer.LoadGraphAsync(small with { Edges = [new("dep", "root")] });
        await CheckFittedAsync(renderer);

        // Mode switch clears the canvas before a new search result is selected.
        await renderer.LoadGraphAsync(GraphViewModel.Empty);
        await CheckAsync(renderer, "cy.elements().length === 0", "Empty mode must clear the graph");
        await renderer.LoadGraphAsync(small);
        await CheckFittedAsync(renderer);
        await renderer.LoadGraphAsync(expanded with { Nodes = expanded.Nodes.Select(n => n.Category == "transitive" ? n with { Category = "impact" } : n).ToArray() });
        await renderer.LoadGraphAsync(small);
        await CheckAsync(renderer, "Math.abs(cy.zoom() - window.smallZoom) < 0.001", "Removing impact nodes should restore readable scale");

        // A git change on a node marks the same nodes and keeps the viewport.
        await renderer.InvokeScript("cy.zoom(0.35); cy.pan({x: 81, y: 47}); window.manualViewport = JSON.stringify({zoom:cy.zoom(),pan:cy.pan()})");
        await renderer.LoadGraphAsync(small with { Nodes = [small.Nodes[0], small.Nodes[1] with { Changed = true }] });
        await CheckAsync(renderer, "cy.getElementById('dep').data('changed') === true && !cy.getElementById('root').data('changed')",
            "Changed nodes must be marked");
        await CheckAsync(renderer, "JSON.stringify({zoom:cy.zoom(),pan:cy.pan()}) === window.manualViewport", "A change mark must keep zoom/pan");
        await CheckAsync(renderer, "cy.getElementById('dep').style('border-color') !== cy.getElementById('root').style('border-color')",
            "Changed nodes must have a different border");

        var star = new GraphViewModel(
            new[] { new ViewNode("root", "Root", "selected") }.Concat(
                Enumerable.Range(0, 59).Select(i => new ViewNode($"leaf{i}", $"Leaf {i}", "dependency"))).ToArray(),
            Enumerable.Range(0, 59).Select(i => new ViewEdge("root", $"leaf{i}")).ToArray(), "root", 0, 0);
        await renderer.LoadGraphAsync(star);
        await CheckFittedAsync(renderer);
        await renderer.InvokeScript("cy.zoom(1); cy.pan({x:900,y:900})");
        await renderer.FitAsync();
        await CheckFittedAsync(renderer);
        await renderer.LoadGraphAsync(GraphViewModel.Empty);
        Console.WriteLine("PASS: renderer expansion/contraction, selection, edges, empty mode, unchanged-data viewport, manual fit, 60-node star");
    }

    private static async Task CheckFittedAsync(GraphRenderer renderer)
    {
        await CheckAsync(renderer,
            // The fit zoom stops at 1, so a small graph shows at full size in the center.
            "(() => { const fit = cy.getFitViewport(cy.elements(), 35); const b = cy.elements().renderedBoundingBox(); return Math.abs(cy.zoom() - Math.min(fit.zoom, 1)) < 0.001 && Math.abs((b.x1 + b.x2) / 2 - cy.width() / 2) < 0.5 && Math.abs((b.y1 + b.y2) / 2 - cy.height() / 2) < 0.5; })()",
            "Viewport must fit and center current elements after layout");
        await CheckAsync(renderer,
            "(() => { const bounds = cy.elements().renderedBoundingBox(); return bounds.x1 >= 34 && bounds.y1 >= 34 && bounds.x2 <= cy.width() - 34 && bounds.y2 <= cy.height() - 34; })()",
            "All rendered elements must fit inside the viewport with padding");
    }

    private static async Task CheckAsync(GraphRenderer renderer, string expression, string message)
    {
        if (await renderer.InvokeScript(expression) != "true") throw new Exception(message);
    }
}
