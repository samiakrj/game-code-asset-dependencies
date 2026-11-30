using AnalysisApi.Unity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AnalysisApi.Tests.TestSupport;

/// <summary>Hosts the API in memory with a fake Unity runner. Searches only the test project Editor folder.</summary>
internal sealed class AnalysisApiFactory(TestUnityProject project) : WebApplicationFactory<Program>
{
    public FakeUnityEditorRunner UnityRunner { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Unity:UseUnityHubLocations", "false");
        builder.UseSetting("Unity:EditorSearchDirectories:0", project.EditorSearchDirectory);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IUnityEditorRunner>();
            services.AddSingleton<IUnityEditorRunner>(UnityRunner);
        });
    }
}
