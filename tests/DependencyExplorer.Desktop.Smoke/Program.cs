using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DependencyExplorer.Core;
using DependencyExplorer.Core.ViewModels;
using DependencyExplorer.Desktop;
using DependencyExplorer.Desktop.Renderer;
using DependencyExplorer.Desktop.Services;

// Opt-in real desktop/API/Unity smoke check. Never runs in the ordinary unit suite.
// It drives the real window through its view model, and through the controls where the check is about the control.
internal static class Program
{
    internal static string ProjectPath = "";
    internal static bool RendererOnly;

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length != 1) { Console.Error.WriteLine("Pass --renderer-only or a disposable Unity project path."); return 2; }
        RendererOnly = args[0] == "--renderer-only";
        if (!RendererOnly) ProjectPath = UnityProjectValidator.Validate(args[0]);
        using var api = ApiHost.Start();
        // The posted check runs once the main window exists, after the application set it up.
        return DependencyExplorer.Desktop.Program.BuildAvaloniaApp(api.Http)
            .AfterSetup(builder => Dispatcher.UIThread.Post(() => _ = Smoke.RunAsync(api.Http)))
            .StartWithClassicDesktopLifetime([]);
    }
}

internal static class Smoke
{
    private static IClassicDesktopStyleApplicationLifetime Desktop =>
        (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;

    internal static async Task RunAsync(HttpClient http)
    {
        try
        {
            var window = (MainWindow)Desktop.MainWindow!;
            await RunAsync(window, window.ViewModel, new AnalysisApiClient(http));
            Console.WriteLine(Program.RendererOnly ? "PASS: renderer regression checks" : "PASS: desktop/API/engines/renderer round trip");
            Desktop.Shutdown(0);
        }
        catch (Exception error) { Console.Error.WriteLine(error); Desktop.Shutdown(1); }
    }

    private static async Task RunAsync(MainWindow window, MainViewModel vm, AnalysisApiClient api)
    {
        // The start page hides the graph while no project is open. The renderer checks need it, so show it for the whole run.
        window.StartPage.IsVisible = false;
        window.GraphArea.IsVisible = true;
        var renderer = window.Renderer;
        await UntilAsync(async () => await renderer.InvokeScript("typeof window.renderGraph === 'function'") == "true", 30);
        await AssertCountAsync(renderer, 0);
        await RendererSmokeTests.RunAsync(renderer);
        await CheckThemeAsync(renderer);
        await CheckNoticeAsync(window, vm);
        await CheckGraphShortcutAsync(vm, renderer);
        await CheckSelectionAsync(window, vm, renderer);
        await CheckCodeAssetSelectionAsync(window, vm, renderer);
        if (Program.RendererOnly) return;
        if (OperatingSystem.IsWindows())
        {
            vm.BrowseCommand.Execute(null);
            await UntilAsync(() => Task.FromResult(FindWindow(null, "Choose Unity project root") != IntPtr.Zero), 10);
            var picker = FindWindow(null, "Choose Unity project root");
            SendMessage(picker, 0x0010, IntPtr.Zero, IntPtr.Zero); // Cancel the native dialog.
            await UntilAsync(() => Task.FromResult(FindWindow(null, "Choose Unity project root") == IntPtr.Zero), 10);
            Console.WriteLine("PASS: native Browse dialog opens and cancels");
        }
        var before = await api.GetProjectInfoAsync(Program.ProjectPath, CancellationToken.None);
        // Click Analyze at once after the path change. After 0.5 s, the path change starts a saved-graph load that ignores the click.
        vm.ProjectPath = Program.ProjectPath;
        Window? ConsentDialog() => Desktop.Windows.SingleOrDefault(w => w.Title == "Required Unity package is missing");
        void ClickDialogButton(Window dialog, string label) => dialog.GetVisualDescendants().OfType<Button>()
            .Single(button => Equals(button.Content, label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        if (!before.IsExporterPackageInstalled)
        {
            var manifestPath = Path.Combine(Program.ProjectPath, "Packages", "manifest.json");
            var manifest = await File.ReadAllBytesAsync(manifestPath);
            vm.AnalyzeCommand.Execute(null);
            await UntilAsync(() => Task.FromResult(ConsentDialog() is not null), 10);
            ClickDialogButton(ConsentDialog()!, "Cancel");
            await UntilAsync(() => Task.FromResult(vm.IsIdle), 10);
            var cancelled = await api.GetProjectInfoAsync(Program.ProjectPath, CancellationToken.None);
            var manifestAfterCancel = await File.ReadAllBytesAsync(manifestPath);
            if (vm.StatusText != "Analysis cancelled. The required Unity exporter package was not installed."
                || cancelled.IsExporterPackageInstalled || cancelled.Snapshot?.Id != before.Snapshot?.Id
                || !manifest.SequenceEqual(manifestAfterCancel))
                throw new Exception("Cancelling the exporter prompt must leave the package, manifest, and graph snapshot untouched.");
            Console.WriteLine("PASS: missing exporter prompts before analysis and cancellation leaves the project unchanged");

            // Hold the same project lock file that the API checks before installing the exporter.
            var tempDirectory = Path.Combine(Program.ProjectPath, "Temp");
            Directory.CreateDirectory(tempDirectory);
            using (var editorLock = new FileStream(Path.Combine(tempDirectory, "UnityLockfile"),
                FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                vm.AnalyzeCommand.Execute(null);
                await UntilAsync(() => Task.FromResult(ConsentDialog() is not null), 10);
                ClickDialogButton(ConsentDialog()!, "Install package");
                Window? CloseUnityDialog() => Desktop.Windows.SingleOrDefault(w => w.Title == "Unity must be closed");
                await UntilAsync(() => Task.FromResult(CloseUnityDialog() is not null), 10);
                var dialog = CloseUnityDialog()!;
                if (vm.IsIdle || !dialog.GetVisualDescendants().OfType<TextBlock>().Any(text =>
                    text.Text == "Please save your work, close the Unity Editor, then click Analyze again."))
                    throw new Exception("Expected a blocking dialog with instructions to close Unity.");
                ClickDialogButton(dialog, "OK");
                await UntilAsync(() => Task.FromResult(vm.IsIdle), 10);
                if (vm.Notice?.Severity != NoticeSeverity.Warning) throw new Exception("The notice bar must tell the user to close Unity.");
                var blocked = await api.GetProjectInfoAsync(Program.ProjectPath, CancellationToken.None);
                var manifestAfterConflict = await File.ReadAllBytesAsync(manifestPath);
                if (blocked.IsExporterPackageInstalled || blocked.Snapshot?.Id != before.Snapshot?.Id
                    || !manifest.SequenceEqual(manifestAfterConflict))
                    throw new Exception("The open Editor must block package installation and graph publication.");
                Console.WriteLine("PASS: open Editor blocks installation and shows instructions to close Unity and retry");
            }
        }
        var status = "";
        // The first import of a new project writes .meta files and settings, so analyze twice before the reuse checks.
        for (var run = 0; run < 2; run++)
        {
            vm.AnalyzeCommand.Execute(null);
            if (vm.IsIdle) throw new Exception("Analyze did not enter busy state.");
            if (vm.CleanUpCommand.CanExecute(null)) throw new Exception("Clean up must be disabled during analysis.");
            if (run == 0 && !before.IsExporterPackageInstalled)
            {
                await UntilAsync(() => Task.FromResult(ConsentDialog() is not null), 10);
                ClickDialogButton(ConsentDialog()!, "Install package");
            }
            await UntilAsync(() =>
            {
                if (ConsentDialog() is not null) throw new Exception("Unexpected exporter confirmation.");
                return Task.FromResult(vm.IsIdle);
            }, 600);
            status = vm.StatusText;
            Console.WriteLine(status);
            if (!status.StartsWith("Analysis completed") && !status.StartsWith("The graphs are current")) throw new Exception(status);
        }
        var after = await api.GetProjectInfoAsync(Program.ProjectPath, CancellationToken.None);
        if (!after.IsExporterPackageInstalled) throw new Exception("Analysis did not install the exporter after consent.");
        await AssertCountAsync(renderer, 0);
        // Typing or pasting a project root loads its published graphs without an analysis or a click.
        vm.ProjectPath = "";
        var pasted = DateTime.UtcNow;
        vm.ProjectPath = Program.ProjectPath;
        await UntilAsync(() => Task.FromResult(vm.StatusText.StartsWith("Loaded saved graphs")), 15);
        status = vm.StatusText;
        if (vm.Graphs.Count != 3) throw new Exception(status);
        Console.WriteLine($"PASS: after {(DateTime.UtcNow - pasted).TotalSeconds:N1} s: {status}");
        vm.AnalyzeCommand.Execute(null);
        await UntilAsync(() => Task.FromResult(vm.IsIdle), 600);
        status = vm.StatusText;
        if (!status.StartsWith("The graphs are current")) throw new Exception("An unchanged project must reuse the loaded graphs: " + status);
        if (vm.StageTimes is not { } checkTimes || !checkTimes.Contains("fingerprint: "))
            throw new Exception("The stage times must list the fingerprint stage.");
        Console.WriteLine("PASS: " + status);
        foreach (var mode in Enum.GetValues<GraphMode>())
        {
            vm.ModeIndex = (int)mode;
            await UntilAsync(async () => await renderer.InvokeScript("cy.nodes().length") == "0", 10);
            var graph = vm.Graphs[mode];
            // The node list hides the exporter package by default.
            var root = graph.Nodes.First(n => !n.Path.StartsWith("Packages/com.gamedev.asset-dependency-visualizer/", StringComparison.Ordinal)
                && graph.Select(n.Id).View.Nodes.Count > 1);
            vm.Explorer.Search = root.Name;
            var list = window.NodeList;
            await UntilAsync(() => Task.FromResult(list.Items.Cast<NodeInfo>().Any(n => n.Id == root.Id)), 10);
            list.SelectedItem = list.Items.Cast<NodeInfo>().First(n => n.Id == root.Id);
            await UntilAsync(async () => int.TryParse(await renderer.InvokeScript("cy.nodes().length"), out var count) && count > 1, 15);
            var expected = graph.Select(root.Id).View.Nodes.Count;
            await AssertCountAsync(renderer, expected);
            var next = graph.Select(root.Id).View.Nodes.First(n => n.Id != root.Id).Id;
            await renderer.InvokeScript($"cy.getElementById({JsonSerializer.Serialize(next)}).emit('tap')");
            await UntilAsync(() => Task.FromResult(vm.Inspector.Node?.Id == next), 15);
            await UntilAsync(async () => await renderer.InvokeScript("cy.nodes('[category=\"selected\"]').id()") == JsonSerializer.Serialize(next), 15);
            await renderer.FitAsync();
            Console.WriteLine($"PASS: {mode}: initial empty canvas, search, {expected} focused nodes, graph click, details, fit");
        }
        await CheckUncommittedChangesAsync(window, vm, renderer);
        await CheckChangesAsync(vm);
    }

    // The close button of the notice bar clears the notice. A later notice opens the bar again.
    // The web view has the focus after a click on the graph. Its shortcuts must still reach the window.
    private static async Task CheckGraphShortcutAsync(MainViewModel vm, GraphRenderer renderer)
    {
        var before = vm.ModeIndex;
        var result = await renderer.InvokeScript(
            "document.dispatchEvent(new KeyboardEvent('keydown', { code: 'Digit2', ctrlKey: true, cancelable: true }))");
        await UntilAsync(() => Task.FromResult(vm.ModeIndex == 1), 5);
        vm.ModeIndex = before;
        // dispatchEvent returns false when the handler cancels the event, so the browser shortcut does not run.
        if (result != "false") throw new Exception("The graph must stop the browser shortcut. dispatchEvent returned " + result);
        Console.WriteLine("PASS: Ctrl+2 in the graph changes the graph mode, and the browser does not handle it");
    }

    private static async Task CheckNoticeAsync(MainWindow window, MainViewModel vm)
    {
        var workspace = window.Workspace.Bounds;
        vm.Notice = new Notice(NoticeSeverity.Error, "First", "Shown");
        if (!window.NoticeBar.IsOpen || !window.NoticePopup.IsOpen) throw new Exception("A notice must open the notice bar.");
        await Task.Delay(300);  // Lets the layout and the open animation run.
        if (window.Workspace.Bounds != workspace)
            throw new Exception($"A notice must not move the workspace. Before {workspace}, after {window.Workspace.Bounds}.");
        // The popup is a separate window, so it can show over the web view. Its bar must be on the graph area.
        var bar = new PixelRect(window.NoticeBar.PointToScreen(default), PixelSize.FromSize(window.NoticeBar.Bounds.Size, window.RenderScaling));
        var graph = new PixelRect(window.Renderer.PointToScreen(default), PixelSize.FromSize(window.Renderer.Bounds.Size, window.RenderScaling));
        if (!bar.Intersects(graph)) throw new Exception($"The notice bar {bar} must float over the graph {graph}.");
        window.NoticeBar.IsOpen = false;  // As the close button does.
        await UntilAsync(() => Task.FromResult(vm.Notice is null && !window.NoticePopup.IsOpen), 5);
        vm.Notice = new Notice(NoticeSeverity.Warning, "Second", "Shown again");
        if (!window.NoticeBar.IsOpen || !window.NoticePopup.IsOpen) throw new Exception("A notice after a close must open the notice bar again.");
        vm.Notice = null;
        if (window.NoticePopup.IsOpen) throw new Exception("No notice must close the notice popup.");
        Console.WriteLine("PASS: the notice floats over the graph, does not move the workspace, closes, and opens again");
    }

    // The renderer follows the application theme and keeps the graph.
    private static async Task CheckThemeAsync(GraphRenderer renderer)
    {
        const string background = "getComputedStyle(document.body).backgroundColor";
        Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
        await UntilAsync(async () => await renderer.InvokeScript("document.documentElement.dataset.theme") == "\"light\"", 10);
        var light = await renderer.InvokeScript(background);
        await renderer.InvokeScript("window.themeViewport = JSON.stringify({zoom:cy.zoom(),pan:cy.pan()})");
        Application.Current.RequestedThemeVariant = ThemeVariant.Dark;
        await UntilAsync(async () => await renderer.InvokeScript("document.documentElement.dataset.theme") == "\"dark\"", 10);
        if (await renderer.InvokeScript(background) == light) throw new Exception("The dark theme must change the graph background.");
        if (await renderer.InvokeScript("JSON.stringify({zoom:cy.zoom(),pan:cy.pan()}) === window.themeViewport") != "true")
            throw new Exception("A theme change must keep the zoom and pan.");
        Application.Current.RequestedThemeVariant = ThemeVariant.Default;
        Console.WriteLine("PASS: the graph follows the light and dark themes and keeps its viewport");
    }

    // Prepare-Fixture.ps1 commits the fixture. An edit to a committed C# file must show its code node.
    private static async Task CheckUncommittedChangesAsync(MainWindow window, MainViewModel vm, GraphRenderer renderer)
    {
        const string file = "Assets/ExplorerSmokeComponent.cs";
        var path = Path.Combine(Program.ProjectPath, file);
        var original = File.ReadAllBytes(path);
        File.AppendAllText(path, "\n// Changed by the desktop smoke test.\n");
        var git = vm.GitChanges;
        try
        {
            vm.Explorer.Search = "";
            vm.ModeIndex = (int)GraphMode.Code;
            git.SourceIndex = 1;
            var list = window.NodeList;
            // Wait for the API result. Before it arrives, the list still shows all nodes.
            await UntilAsync(() => Task.FromResult(git.Info.Contains("changed file", StringComparison.Ordinal)
                && list.Items.Cast<NodeInfo>().Any(n => n.Path.StartsWith(file + ":", StringComparison.Ordinal))), 30);
            var listed = list.Items.Cast<NodeInfo>().ToArray();
            if (listed.Any(n => !n.Path.Contains(file, StringComparison.Ordinal)))
                throw new Exception("Uncommitted lists unchanged code nodes: " + string.Join(", ", listed.Select(n => n.Name)));
            var changed = listed.First();
            list.SelectedItem = changed;
            await UntilAsync(async () => await renderer.InvokeScript(
                $"cy.getElementById({JsonSerializer.Serialize(changed.Id)}).data('changed') === true") == "true", 15);
            Console.WriteLine($"PASS: Uncommitted lists and marks {changed.Name} after an edit to {file}");

            // Commit… opens the history. The fixture commit added the file, so it lists the same node.
            git.SourceIndex = 2;
            var commits = window.CommitBox;
            await UntilAsync(() => Task.FromResult(commits.IsVisible && commits.IsDropDownOpen && commits.ItemCount > 0), 15);
            // Select the oldest commit with the keyboard. The text box keeps the focus, as after a click in the box.
            var box = commits.GetVisualDescendants().OfType<TextBox>().First();
            box.Focus();
            void Press(Key key) => box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, Source = box });
            var requests = git.Requests;
            for (var i = 0; i <= commits.ItemCount; i++) Press(Key.Down);
            await Task.Delay(300);
            if (git.Requests != requests) throw new Exception("Browsing the open commit list must not read git changes.");
            Press(Key.Enter);
            await UntilAsync(() => Task.FromResult(git.Info.StartsWith("In ", StringComparison.Ordinal)
                && list.Items.Cast<NodeInfo>().Any(n => n.Id == changed.Id)), 15);
            if (commits.SelectedIndex != commits.ItemCount - 1 || commits.IsDropDownOpen || git.Requests != requests + 1)
                throw new Exception($"Down and Enter must select the last commit and close the list: index {commits.SelectedIndex}");
            Console.WriteLine($"PASS: Commit… history picker selects with Down and Enter (one request), and lists {changed.Name}: {git.Info}");
        }
        finally
        {
            File.WriteAllBytes(path, original);
            git.SourceIndex = 0;
        }
    }

    // Adding a type to an existing script changes only C# contents, so Roslyn runs without Unity.
    private static async Task CheckChangesAsync(MainViewModel vm)
    {
        var script = Directory.EnumerateFiles(Path.Combine(Program.ProjectPath, "Assets"), "*.cs", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal).First();
        var addedType = "ExplorerSmokeAdded" + Guid.NewGuid().ToString("N")[..8];
        File.AppendAllText(script, $"\npublic class {addedType} {{ }}\n");
        vm.ModeIndex = (int)GraphMode.Code;
        vm.AnalyzeCommand.Execute(null);
        await UntilAsync(() => Task.FromResult(vm.IsIdle), 600);
        var status = vm.StatusText;
        if (!status.StartsWith("Analysis completed") || !status.Contains("+1 / −0 code nodes"))
            throw new Exception("Adding a type must report one added code node: " + status);
        if (vm.StageTimes is not { } stageTimes || !stageTimes.Contains("roslyn.codeGraph: "))
            throw new Exception("The stage times must list the Roslyn stages.");
        var changes = vm.Inspector.Tabs.SingleOrDefault(tab => tab.Summary is not null)
            ?? throw new Exception("The Changes list is missing after Analyze.");
        changes.SelectedItem = changes.Items.Single(item => item.ToString()!.Contains(addedType));
        await UntilAsync(() => Task.FromResult(vm.Inspector.Node?.Name.StartsWith(addedType) == true), 15);
        Console.WriteLine($"PASS: Changes list lists and selects {addedType}. {status}");
    }

    private static async Task CheckCodeAssetSelectionAsync(MainWindow window, MainViewModel vm, GraphRenderer renderer)
    {
        vm.Graphs[GraphMode.CodeAsset] = GraphQueryService.BuildAll(
            """{"items":[{"_guid":"prefab","_name":"Demo Prefab","_type":"Prefab","_dependencies":[]}]}""",
            """{"schemaVersion":1,"nodes":[{"id":"T:Controller","name":"Controller","kind":"Class","declarations":[]}],"edges":[],"fileEdges":[]}""",
            """{"schemaVersion":1,"edges":[{"sourceNodeId":"prefab","targetNodeId":"T:Controller","relationship":"UsesScript"}],"diagnostics":[]}""").CodeAsset;
        vm.ModeIndex = (int)GraphMode.CodeAsset;
        var list = window.NodeList;
        await UntilAsync(() => Task.FromResult(list.Items.Count == 2), 10);
        list.SelectedItem = list.Items.Cast<NodeInfo>().Single(node => node.Id == "prefab");
        await UntilAsync(async () => await renderer.InvokeScript("cy.edges().filter('[relationship = \"UsesScript\"]').length") == "1", 15);
        await renderer.InvokeScript("cy.getElementById('T:Controller').emit('tap')");
        await UntilAsync(async () => await renderer.InvokeScript("cy.nodes('[category=\"selected\"]').id()") == "\"T:Controller\"", 15);
        if (vm.Inspector.Node?.Kind.Contains("Code · Class") != true || (list.SelectedItem as NodeInfo)?.Id != "T:Controller")
            throw new Exception("Code-Asset tap did not update the inspector and the list selection.");
        vm.Graphs.Remove(GraphMode.CodeAsset);
        vm.ModeIndex = (int)GraphMode.Asset;
        await UntilAsync(async () => await renderer.InvokeScript("cy.nodes().length") == "0", 10);
        Console.WriteLine("PASS: Code-Asset relationship rendering and mixed-node selection round trip");
    }

    private static async Task CheckSelectionAsync(MainWindow window, MainViewModel vm, GraphRenderer renderer)
    {
        vm.Graphs[GraphMode.Asset] = GraphQueryService.BuildAssets(JsonSerializer.Serialize(new {
            items = new[] { "root", "dep" }.Select(id => new { _guid = id, _name = id, _path = "Assets/" + id,
                _type = "Asset", _dependencies = id == "root" ? new[] { "dep" } : Array.Empty<string>() })
        }));
        vm.Explorer.Show(vm.ActiveGraph, null);
        var list = window.NodeList;
        foreach (var filtered in new[] { true, false })
        foreach (var query in new[] { false, true })
        {
            window.SearchBox.Text = filtered ? "root" : "";
            await UntilAsync(() => Task.FromResult(list.Items.Count == (filtered ? 1 : 2)), 10);
            list.SelectedItem = list.Items.Cast<NodeInfo>().Single(n => n.Id == "root");
            await UntilAsync(async () => await renderer.InvokeScript("cy.nodes('[category=\"selected\"]').id()") == "\"root\"", 15);
            if (query)
            {
                var dependencies = vm.Inspector.Tabs[0];
                dependencies.SelectedItem = dependencies.Items.Cast<NodeInfo>().Single(n => n.Id == "dep");
            }
            else await renderer.InvokeScript("cy.getElementById('dep').emit('tap')");
            await UntilAsync(async () => await renderer.InvokeScript("cy.nodes('[category=\"selected\"]').id()") == "\"dep\"", 15);
            if (filtered ? list.SelectedItem is not null : (list.SelectedItem as NodeInfo)?.Id != "dep")
                throw new Exception($"Results list must sync after {(query ? "query" : "graph")} selection (filtered: {filtered}).");
            list.SelectedItem = list.Items.Cast<NodeInfo>().Single(n => n.Id == "root");
            await UntilAsync(async () => await renderer.InvokeScript("cy.nodes('[category=\"selected\"]').id()") == "\"root\"", 15);
        }
        // Alt+Left and the mouse forward button in the graph step through the history: root, dep, root.
        await renderer.InvokeScript("document.dispatchEvent(new KeyboardEvent('keydown', { code: 'ArrowLeft', altKey: true, cancelable: true }))");
        await UntilAsync(async () => await renderer.InvokeScript("cy.nodes('[category=\"selected\"]').id()") == "\"dep\"", 15);
        await renderer.InvokeScript("document.dispatchEvent(new MouseEvent('mouseup', { button: 4, cancelable: true }))");
        await UntilAsync(async () => await renderer.InvokeScript("cy.nodes('[category=\"selected\"]').id()") == "\"root\"", 15);
        Console.WriteLine("PASS: Alt+Left and the mouse forward button in the graph go back and forward");
        // A path change clears the graphs and the canvas. The empty start path is not a change, so use another one.
        vm.ProjectPath = "not a project";
        await UntilAsync(async () => await renderer.InvokeScript("cy.nodes().length") == "0", 10);
        vm.Explorer.Search = "";
        Console.WriteLine("PASS: graph/query selections sync filtered/unfiltered results and allow reselecting the previous node");
    }

    private static async Task AssertCountAsync(GraphRenderer renderer, int expected)
    {
        var actual = await renderer.InvokeScript("cy.nodes().length");
        if (actual != expected.ToString()) throw new Exception($"Expected {expected} rendered nodes; got {actual}.");
    }

    private static async Task UntilAsync(Func<Task<bool>> check, int seconds)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < deadline)
        {
            try { if (await check()) return; } catch (InvalidOperationException) { }
            await Task.Delay(150);
        }
        throw new TimeoutException("Desktop smoke condition did not complete.");
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? className, string title);
    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
}
