using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using FluentAvalonia.Styling;
using Avalonia.VisualTree;
using DependencyExplorer.Core;
using DependencyExplorer.Desktop;
using DependencyExplorer.Desktop.Renderer;
using DependencyExplorer.Desktop.Services;

// Opt-in real desktop/API/Unity smoke check. Never runs in the ordinary unit suite.
internal static class Program
{
    internal static string ProjectPath = "";
    internal static bool RendererOnly;
    internal static HttpClient Api = null!;
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length != 1) { Console.Error.WriteLine("Pass --renderer-only or a disposable Unity project path."); return 2; }
        RendererOnly = args[0] == "--renderer-only";
        if (!RendererOnly) ProjectPath = UnityProjectValidator.Validate(args[0]);
        using var api = ApiHost.Start();
        Api = api.Http;
        return AppBuilder.Configure<SmokeApp>().UsePlatformDetect().StartWithClassicDesktopLifetime([]);
    }
}

internal sealed class SmokeApp : Application
{
    public override void Initialize() => Styles.Add(new FluentAvaloniaTheme());
    public override void OnFrameworkInitializationCompleted()
    {
        var desktop = (IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!;
        var window = new MainWindow(Program.Api);
        desktop.MainWindow = window;
        window.Opened += async (_, _) =>
        {
            try { await RunAsync(window); Console.WriteLine(Program.RendererOnly ? "PASS: renderer regression checks" : "PASS: desktop/API/engines/renderer round trip"); desktop.Shutdown(0); }
            catch (Exception error) { Console.Error.WriteLine(error); desktop.Shutdown(1); }
        };
        base.OnFrameworkInitializationCompleted();
    }

    private static T Field<T>(MainWindow window, string name) =>
        (T)typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;

    private static async Task RunAsync(MainWindow window)
    {
        var renderer = Field<GraphRenderer>(window, "_renderer");
        await UntilAsync(async () => await renderer.InvokeScript("typeof window.renderGraph === 'function'") == "true", 30);
        await AssertCountAsync(renderer, 0);
        await RendererSmokeTests.RunAsync(renderer);
        await CheckSelectionAsync(window, renderer);
        await CheckCodeAssetSelectionAsync(window, renderer);
        if (Program.RendererOnly) return;
        if (OperatingSystem.IsWindows())
        {
            Field<Button>(window, "_browse").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => Task.FromResult(FindWindow(null, "Choose Unity project root") != IntPtr.Zero), 10);
            var picker = FindWindow(null, "Choose Unity project root");
            SendMessage(picker, 0x0010, IntPtr.Zero, IntPtr.Zero); // Cancel the native dialog.
            await UntilAsync(() => Task.FromResult(FindWindow(null, "Choose Unity project root") == IntPtr.Zero), 10);
            Console.WriteLine("PASS: native Browse dialog opens and cancels");
        }
        var api = new AnalysisApiClient(Field<HttpClient>(window, "_http"));
        var before = await api.GetProjectInfoAsync(Program.ProjectPath, CancellationToken.None);
        // Click Analyze at once after the path change. After 0.5 s, the path change starts a saved-graph load that ignores the click.
        Field<TextBox>(window, "_path").Text = Program.ProjectPath;
        var analyze = Field<Button>(window, "_analyze");
        var desktop = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
        Window? ConsentDialog() => desktop.Windows.SingleOrDefault(w => w.Title == "Required Unity package is missing");
        void ClickDialogButton(Window dialog, string label) => dialog.GetVisualDescendants().OfType<Button>()
            .Single(button => Equals(button.Content, label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        if (!before.IsExporterPackageInstalled)
        {
            var manifestPath = Path.Combine(Program.ProjectPath, "Packages", "manifest.json");
            var manifest = await File.ReadAllBytesAsync(manifestPath);
            analyze.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(() => Task.FromResult(ConsentDialog() is not null), 10);
            ClickDialogButton(ConsentDialog()!, "Cancel");
            await UntilAsync(() => Task.FromResult(analyze.IsEnabled), 10);
            var cancelled = await api.GetProjectInfoAsync(Program.ProjectPath, CancellationToken.None);
            var manifestAfterCancel = await File.ReadAllBytesAsync(manifestPath);
            if (Field<TextBlock>(window, "_status").Text != "Analysis cancelled. The required Unity exporter package was not installed."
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
                analyze.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await UntilAsync(() => Task.FromResult(ConsentDialog() is not null), 10);
                ClickDialogButton(ConsentDialog()!, "Install package");
                Window? CloseUnityDialog() => desktop.Windows.SingleOrDefault(w => w.Title == "Unity must be closed");
                await UntilAsync(() => Task.FromResult(CloseUnityDialog() is not null), 10);
                var dialog = CloseUnityDialog()!;
                if (analyze.IsEnabled || !dialog.GetVisualDescendants().OfType<TextBlock>().Any(text =>
                    text.Text == "Please save your work, close the Unity Editor, then click Analyze again."))
                    throw new Exception("Expected a blocking dialog with instructions to close Unity.");
                ClickDialogButton(dialog, "OK");
                await UntilAsync(() => Task.FromResult(analyze.IsEnabled), 10);
                var blocked = await api.GetProjectInfoAsync(Program.ProjectPath, CancellationToken.None);
                var manifestAfterConflict = await File.ReadAllBytesAsync(manifestPath);
                if (blocked.IsExporterPackageInstalled || blocked.Snapshot?.Id != before.Snapshot?.Id
                    || !manifest.SequenceEqual(manifestAfterConflict))
                    throw new Exception("The open Editor must block package installation and graph publication.");
                Console.WriteLine("PASS: open Editor blocks installation and shows instructions to close Unity and retry");
            }
        }
        var statusText = Field<TextBlock>(window, "_status");
        var status = "";
        // The first import of a new project writes .meta files and settings, so analyze twice before the reuse checks.
        for (var run = 0; run < 2; run++)
        {
            analyze.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (analyze.IsEnabled) throw new Exception("Analyze did not enter busy state.");
            if (Field<Button>(window, "_cleanup").IsEnabled) throw new Exception("Clean up must be disabled during analysis.");
            if (run == 0 && !before.IsExporterPackageInstalled)
            {
                await UntilAsync(() => Task.FromResult(ConsentDialog() is not null), 10);
                ClickDialogButton(ConsentDialog()!, "Install package");
            }
            await UntilAsync(() =>
            {
                if (ConsentDialog() is not null) throw new Exception("Unexpected exporter confirmation.");
                return Task.FromResult(analyze.IsEnabled);
            }, 600);
            status = statusText.Text ?? "";
            Console.WriteLine(status);
            if (!status.StartsWith("Analysis completed") && !status.StartsWith("The graphs are current")) throw new Exception(status);
        }
        var after = await api.GetProjectInfoAsync(Program.ProjectPath, CancellationToken.None);
        if (!after.IsExporterPackageInstalled) throw new Exception("Analysis did not install the exporter after consent.");
        await AssertCountAsync(renderer, 0);
        // Typing or pasting a project root loads its published graphs without an analysis or a click.
        Field<TextBox>(window, "_path").Text = "";
        var pasted = DateTime.UtcNow;
        Field<TextBox>(window, "_path").Text = Program.ProjectPath;
        await UntilAsync(() => Task.FromResult((statusText.Text ?? "").StartsWith("Loaded saved graphs")), 15);
        status = statusText.Text ?? "";
        if (Field<Dictionary<GraphMode, IGraphQueryService>>(window, "_graphs").Count != 3) throw new Exception(status);
        Console.WriteLine($"PASS: after {(DateTime.UtcNow - pasted).TotalSeconds:N1} s: {status}");
        analyze.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await UntilAsync(() => Task.FromResult(analyze.IsEnabled), 600);
        status = statusText.Text ?? "";
        if (!status.StartsWith("The graphs are current")) throw new Exception("An unchanged project must reuse the loaded graphs: " + status);
        if (ToolTip.GetTip(statusText) is not string checkTimes || !checkTimes.Contains("fingerprint: "))
            throw new Exception("The status tooltip must list the stage times.");
        Console.WriteLine("PASS: " + status);
        foreach (var mode in Enum.GetValues<GraphMode>())
        {
            Field<ComboBox>(window, "_mode").SelectedIndex = (int)mode;
            await UntilAsync(async () => await renderer.InvokeScript("cy.nodes().length") == "0", 10);
            var graphs = Field<Dictionary<GraphMode, IGraphQueryService>>(window, "_graphs");
            var graph = graphs[mode];
            // The node list hides the exporter package by default.
            var root = graph.Nodes.First(n => !n.Path.StartsWith("Packages/com.gamedev.asset-dependency-visualizer/", StringComparison.Ordinal)
                && graph.Select(n.Id).View.Nodes.Count > 1);
            Field<TextBox>(window, "_search").Text = root.Name;
            var list = Field<ListBox>(window, "_nodes");
            await UntilAsync(() => Task.FromResult(list.Items.Cast<NodeInfo>().Any(n => n.Id == root.Id)), 10);
            list.SelectedItem = list.Items.Cast<NodeInfo>().First(n => n.Id == root.Id);
            await UntilAsync(async () => int.TryParse(await renderer.InvokeScript("cy.nodes().length"), out var count) && count > 1, 15);
            var expected = graph.Select(root.Id).View.Nodes.Count;
            await AssertCountAsync(renderer, expected);
            var next = graph.Select(root.Id).View.Nodes.First(n => n.Id != root.Id).Id;
            await renderer.InvokeScript($"cy.getElementById({JsonSerializer.Serialize(next)}).emit('tap')");
            await UntilAsync(() => Task.FromResult((Field<TextBlock>(window, "_metadata").Text ?? "").Contains("ID: " + next)), 15);
            await UntilAsync(async () => await renderer.InvokeScript("cy.nodes('[category=\"selected\"]').id()") == JsonSerializer.Serialize(next), 15);
            await renderer.FitAsync();
            Console.WriteLine($"PASS: {mode}: initial empty canvas, search, {expected} focused nodes, graph click, details, fit");
        }
        await CheckUncommittedChangesAsync(window, renderer);
        await CheckChangesAsync(window, analyze, statusText);
    }

    // Prepare-Fixture.ps1 commits the fixture. An edit to a committed C# file must show its code node.
    private static async Task CheckUncommittedChangesAsync(MainWindow window, GraphRenderer renderer)
    {
        const string file = "Assets/ExplorerSmokeComponent.cs";
        var path = Path.Combine(Program.ProjectPath, file);
        var original = File.ReadAllBytes(path);
        File.AppendAllText(path, "\n// Changed by the desktop smoke test.\n");
        try
        {
            Field<TextBox>(window, "_search").Text = "";
            Field<ComboBox>(window, "_mode").SelectedIndex = (int)GraphMode.Code;
            Field<ComboBox>(window, "_changes").SelectedIndex = 1;
            var list = Field<ListBox>(window, "_nodes");
            var info = Field<TextBlock>(window, "_changesInfo");
            // Wait for the API result. Before it arrives, the list still shows all nodes.
            await UntilAsync(() => Task.FromResult((info.Text ?? "").Contains("changed file", StringComparison.Ordinal)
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
            Field<ComboBox>(window, "_changes").SelectedIndex = 2;
            var commits = Field<ComboBox>(window, "_commit");
            await UntilAsync(() => Task.FromResult(commits.IsVisible && commits.IsDropDownOpen && commits.ItemCount > 0), 15);
            // Select the oldest commit with the keyboard. The text box keeps the focus, as after a click in the box.
            var box = commits.GetVisualDescendants().OfType<TextBox>().First();
            box.Focus();
            void Press(Key key) => box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, Source = box });
            var requests = Field<int>(window, "_changesVersion");
            for (var i = 0; i <= commits.ItemCount; i++) Press(Key.Down);
            await Task.Delay(300);
            if (Field<int>(window, "_changesVersion") != requests)
                throw new Exception("Browsing the open commit list must not read git changes.");
            Press(Key.Enter);
            await UntilAsync(() => Task.FromResult((info.Text ?? "").StartsWith("In ", StringComparison.Ordinal)
                && list.Items.Cast<NodeInfo>().Any(n => n.Id == changed.Id)), 15);
            if (commits.SelectedIndex != commits.ItemCount - 1 || commits.IsDropDownOpen || Field<int>(window, "_changesVersion") != requests + 1)
                throw new Exception($"Down and Enter must select the last commit and close the list: index {commits.SelectedIndex}");
            Console.WriteLine($"PASS: Commit… history picker selects with Down and Enter (one request), and lists {changed.Name}: {info.Text}");
        }
        finally
        {
            File.WriteAllBytes(path, original);
            Field<ComboBox>(window, "_changes").SelectedIndex = 0;
        }
    }

    // Adding a type to an existing script changes only C# contents, so Roslyn runs without Unity.
    private static async Task CheckChangesAsync(MainWindow window, Button analyze, TextBlock statusText)
    {
        var script = Directory.EnumerateFiles(Path.Combine(Program.ProjectPath, "Assets"), "*.cs", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal).First();
        var addedType = "ExplorerSmokeAdded" + Guid.NewGuid().ToString("N")[..8];
        File.AppendAllText(script, $"\npublic class {addedType} {{ }}\n");
        Field<ComboBox>(window, "_mode").SelectedIndex = (int)GraphMode.Code;
        analyze.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await UntilAsync(() => Task.FromResult(analyze.IsEnabled), 600);
        var status = statusText.Text ?? "";
        if (!status.StartsWith("Analysis completed") || !status.Contains("+1 / −0 code nodes"))
            throw new Exception("Adding a type must report one added code node: " + status);
        if (ToolTip.GetTip(statusText) is not string stageTimes || !stageTimes.Contains("roslyn.codeGraph: "))
            throw new Exception("The status tooltip must list the Roslyn stages.");
        var changes = Field<TabControl>(window, "_queries").Items.OfType<TabItem>().SingleOrDefault(tab => Equals(tab.Tag, "changes"))
            ?? throw new Exception("The Changes tab is missing after Analyze.");
        var list = ((Panel)changes.Content!).Children.OfType<ListBox>().Single();
        list.SelectedItem = list.Items.Cast<object>().Single(item => item.ToString()!.Contains(addedType));
        await UntilAsync(() => Task.FromResult((Field<TextBlock>(window, "_metadata").Text ?? "").StartsWith(addedType)), 15);
        Console.WriteLine($"PASS: Changes tab lists and selects {addedType}. {status}");
    }

    private static async Task CheckCodeAssetSelectionAsync(MainWindow window, GraphRenderer renderer)
    {
        var graphs = Field<Dictionary<GraphMode, IGraphQueryService>>(window, "_graphs");
        graphs[GraphMode.CodeAsset] = GraphQueryService.BuildAll(
            """{"items":[{"_guid":"prefab","_name":"Demo Prefab","_type":"Prefab","_dependencies":[]}]}""",
            """{"schemaVersion":1,"nodes":[{"id":"T:Controller","name":"Controller","kind":"Class","declarations":[]}],"edges":[],"fileEdges":[]}""",
            """{"schemaVersion":1,"edges":[{"sourceNodeId":"prefab","targetNodeId":"T:Controller","relationship":"UsesScript"}],"diagnostics":[]}""").CodeAsset;
        var mode = Field<ComboBox>(window, "_mode");
        mode.SelectedIndex = (int)GraphMode.CodeAsset;
        var list = Field<ListBox>(window, "_nodes");
        await UntilAsync(() => Task.FromResult(list.Items.Count == 2), 10);
        list.SelectedItem = list.Items.Cast<NodeInfo>().Single(node => node.Id == "prefab");
        await UntilAsync(async () => await renderer.InvokeScript("cy.edges().filter('[relationship = \"UsesScript\"]').length") == "1", 15);
        await renderer.InvokeScript("cy.getElementById('T:Controller').emit('tap')");
        await UntilAsync(async () => await renderer.InvokeScript("cy.nodes('[category=\"selected\"]').id()") == "\"T:Controller\"", 15);
        var metadata = Field<TextBlock>(window, "_metadata").Text ?? "";
        if (!metadata.Contains("Code · Class") || (list.SelectedItem as NodeInfo)?.Id != "T:Controller")
            throw new Exception("Code-Asset tap did not update metadata and search selection.");
        graphs.Remove(GraphMode.CodeAsset);
        mode.SelectedIndex = (int)GraphMode.Asset;
        await UntilAsync(async () => await renderer.InvokeScript("cy.nodes().length") == "0", 10);
        Console.WriteLine("PASS: Code-Asset relationship rendering and mixed-node selection round trip");
    }

    private static async Task CheckSelectionAsync(MainWindow window, GraphRenderer renderer)
    {
        var graphs = Field<Dictionary<GraphMode, IGraphQueryService>>(window, "_graphs");
        graphs[GraphMode.Asset] = GraphQueryService.BuildAssets(JsonSerializer.Serialize(new {
            items = new[] { "root", "dep" }.Select(id => new { _guid = id, _name = id, _path = "Assets/" + id,
                _type = "Asset", _dependencies = id == "root" ? new[] { "dep" } : Array.Empty<string>() })
        }));
        var search = Field<TextBox>(window, "_search");
        var list = Field<ListBox>(window, "_nodes");
        foreach (var filtered in new[] { true, false })
        foreach (var query in new[] { false, true })
        {
            search.Text = filtered ? "root" : "";
            await UntilAsync(() => Task.FromResult(list.Items.Count == (filtered ? 1 : 2)), 10);
            list.SelectedItem = list.Items.Cast<NodeInfo>().Single(n => n.Id == "root");
            await UntilAsync(async () => await renderer.InvokeScript("cy.nodes('[category=\"selected\"]').id()") == "\"root\"", 15);
            if (query)
            {
                var tab = (TabItem)Field<TabControl>(window, "_queries").Items[0]!;
                var dependencies = (ListBox)tab.Content!;
                dependencies.SelectedItem = dependencies.Items.Cast<NodeInfo>().Single(n => n.Id == "dep");
            }
            else await renderer.InvokeScript("cy.getElementById('dep').emit('tap')");
            await UntilAsync(async () => await renderer.InvokeScript("cy.nodes('[category=\"selected\"]').id()") == "\"dep\"", 15);
            if (filtered ? list.SelectedItem is not null : (list.SelectedItem as NodeInfo)?.Id != "dep")
                throw new Exception($"Results list must sync after {(query ? "query" : "graph")} selection (filtered: {filtered}).");
            list.SelectedItem = list.Items.Cast<NodeInfo>().Single(n => n.Id == "root");
            await UntilAsync(async () => await renderer.InvokeScript("cy.nodes('[category=\"selected\"]').id()") == "\"root\"", 15);
        }
        Field<TextBox>(window, "_path").Text = "";
        await UntilAsync(async () => await renderer.InvokeScript("cy.nodes().length") == "0", 10);
        search.Text = "";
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
