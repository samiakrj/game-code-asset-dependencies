using AnalysisApi;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;

namespace DependencyExplorer.Desktop.Services;

/// <summary>Runs the Analysis API in this process on a loopback port. The application needs no separate API process.</summary>
public sealed class ApiHost : IDisposable
{
    private readonly WebApplication _app;

    private ApiHost(WebApplication app, Uri address)
    {
        _app = app;
        Address = address;
        // An analysis that runs Unity can take many minutes.
        Http = new HttpClient { BaseAddress = address, Timeout = TimeSpan.FromMinutes(30) };
    }

    /// <summary>The API base address, for example <c>http://127.0.0.1:52144/</c>.</summary>
    public Uri Address { get; }

    /// <summary>A client for <see cref="Address"/>. The host owns and disposes it.</summary>
    public HttpClient Http { get; }

    /// <summary>Starts the API. Port 0 selects a free port.</summary>
    public static ApiHost Start(int port = 0)
    {
        // The content root is the application folder, so the API finds its appsettings.json for any working directory.
        var app = AnalysisApiApp.Create([$"--urls=http://127.0.0.1:{port}", $"--contentRoot={AppContext.BaseDirectory}"]);
        app.StartAsync().GetAwaiter().GetResult();
        var address = app.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.Single();
        return new ApiHost(app, new Uri(address.TrimEnd('/') + "/"));
    }

    public void Dispose()
    {
        Http.Dispose();
        // The window cancels its requests when it closes. Do not wait long for a request that ignores the cancellation.
        // Run on the thread pool. The UI thread keeps the Avalonia synchronization context after its dispatcher stops,
        // so a continuation posted there never runs and the wait never ends.
        Task.Run(async () =>
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await _app.StopAsync(timeout.Token);
            await _app.DisposeAsync();
        }).GetAwaiter().GetResult();
    }
}
