using System.Text.Json;
using Avalonia.Controls;
using DependencyExplorer.Core;

namespace DependencyExplorer.Desktop.Renderer;

public sealed class GraphRenderer : NativeWebView
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private GraphViewModel _pending = GraphViewModel.Empty;
    private bool _ready;
    public event Action<string>? NodeSelected;
    public event Action<ViewEdge>? EdgeSelected;
    public event Action<string>? Failed;

    public GraphRenderer()
    {
        NavigationCompleted += async (_, args) =>
        {
            _ready = args.IsSuccess;
            if (!_ready) { Failed?.Invoke("The local renderer could not load. Check the WebView2 runtime."); return; }
            await LoadGraphAsync(_pending);
        };
        WebMessageReceived += (_, args) =>
        {
            if (string.IsNullOrEmpty(args.Body)) return;
            try
            {
                using var message = JsonDocument.Parse(args.Body);

                var type = message.RootElement.GetProperty("type").GetString();

                if (type == "nodeSelected")
                {
                    var id = message.RootElement.GetProperty("id").GetString();
                    if (id is not null && _pending.Nodes.Any(n => n.Id == id)) NodeSelected?.Invoke(id);
                }

                if (type == "edgeSelected")
                {
                    var id = message.RootElement.GetProperty("id").Deserialize<ViewEdge>(JsonOptions);
                    if (id != null) EdgeSelected?.Invoke(id);
                }
            }
            catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException)
            { Failed?.Invoke("Invalid renderer message: " + error.Message); }
        };
        Source = new Uri(Path.Combine(AppContext.BaseDirectory, "Renderer", "Web", "index.html"));
    }

    public async Task LoadGraphAsync(GraphViewModel view)
    {
        _pending = view;
        if (!_ready) return;
        try
        {
            var result = await InvokeScript($"window.renderGraph({JsonSerializer.Serialize(view, JsonOptions)})");
            if (result != "true") Failed?.Invoke("The graph renderer did not complete. Check the bundled renderer files and WebView2 runtime.");
        }
        catch (Exception error) { Failed?.Invoke("Renderer error: " + error.Message); }
    }

    public async Task FitAsync()
    {
        if (!_ready) return;
        try { await InvokeScript("window.fitGraph()"); }
        catch (Exception error) { Failed?.Invoke("Renderer error: " + error.Message); }
    }
}
