using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform;
using DependencyExplorer.Core;

namespace DependencyExplorer.Desktop.Renderer;

public sealed class GraphRenderer : NativeWebView
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private GraphViewModel _pending = GraphViewModel.Empty;
    private string _theme = "light";
    private bool _ready;
    public event Action<string>? NodeSelected;
    public event Action<ViewEdge>? EdgeSelected;
    public event Action<string>? Failed;
    /// <summary>A shortcut key that the user pressed while the graph had the focus.</summary>
    public event Action<Key, KeyModifiers>? KeyPressed;

    public GraphRenderer()
    {
        // Keep the browser data outside the application folder. An update can replace that folder, and it can be read-only.
        EnvironmentRequested += (_, args) =>
        {
            if (args is WindowsWebView2EnvironmentRequestedEventArgs windows)
                windows.UserDataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Refscope", "WebView2");
        };
        NavigationCompleted += async (_, args) =>
        {
            _ready = args.IsSuccess;
            if (!_ready) { Failed?.Invoke("The local renderer could not load. Check the WebView2 runtime."); return; }
            await SetThemeAsync(_theme);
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

                if (type == "key" && ToKey(message.RootElement.GetProperty("code").GetString()) is { } key)
                {
                    var root = message.RootElement;
                    var modifiers = (root.GetProperty("ctrl").GetBoolean() ? KeyModifiers.Control : 0)
                        | (root.GetProperty("alt").GetBoolean() ? KeyModifiers.Alt : 0)
                        | (root.GetProperty("shift").GetBoolean() ? KeyModifiers.Shift : 0);
                    KeyPressed?.Invoke(key, modifiers);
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

    // Converts a browser key code ("KeyF", "Digit1", "F5") or key ("f", "1") to an Avalonia key.
    private static Key? ToKey(string? code) => code switch
    {
        [var c] when char.IsLetter(c) => Enum.TryParse<Key>(char.ToUpperInvariant(c).ToString(), out var key) ? key : null,
        [var c] when char.IsDigit(c) => Enum.TryParse<Key>("D" + c, out var key) ? key : null,
        ['K', 'e', 'y', .. var letter] => Enum.TryParse<Key>(letter, out var key) ? key : null,
        ['D', 'i', 'g', 'i', 't', .. var digit] => Enum.TryParse<Key>("D" + digit, out var key) ? key : null,
        ['A', 'r', 'r', 'o', 'w', .. var arrow] => Enum.TryParse<Key>(arrow, out var key) ? key : null,
        _ => Enum.TryParse<Key>(code, out var key) ? key : null
    };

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

    /// <summary>Applies the <c>light</c> or <c>dark</c> colors. Keeps the graph, zoom, and pan.</summary>
    public async Task SetThemeAsync(string theme)
    {
        _theme = theme;
        if (!_ready) return;
        try { await InvokeScript($"window.setTheme({JsonSerializer.Serialize(theme)})"); }
        catch (Exception error) { Failed?.Invoke("Renderer error: " + error.Message); }
    }

    // ICoreWebView2Controller3. put_RasterizationScale is slot 29 of its table: IUnknown 3, Controller 23, Controller2 2, then the getter.
    private static readonly Guid Controller3Id = new("f9614724-5d2b-41dc-aef7-73d62b51543b");
    private const int PutRasterizationScaleSlot = 29;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int PutRasterizationScale(IntPtr controller, double scale);

    /// <summary>Sets the display scale of the graph. WebView2 reads a new scale only when the window moves to another monitor,
    /// so a scale change on the same monitor leaves the graph at the old size.</summary>
    public void SetScale(double scale)
    {
        if (TryGetPlatformHandle() is not IWindowsWebView2PlatformHandle { CoreWebView2Controller: var controller } || controller == IntPtr.Zero
            || Marshal.QueryInterface(controller, Controller3Id, out var controller3) < 0) return;
        try
        {
            var put = Marshal.ReadIntPtr(Marshal.ReadIntPtr(controller3), PutRasterizationScaleSlot * IntPtr.Size);
            Marshal.GetDelegateForFunctionPointer<PutRasterizationScale>(put)(controller3, scale);
        }
        finally { Marshal.Release(controller3); }
    }

    public async Task FitAsync()
    {
        if (!_ready) return;
        try { await InvokeScript("window.fitGraph()"); }
        catch (Exception error) { Failed?.Invoke("Renderer error: " + error.Message); }
    }
}
