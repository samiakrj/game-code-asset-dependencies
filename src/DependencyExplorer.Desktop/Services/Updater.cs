using DependencyExplorer.Core.ViewModels;
using Velopack;
using Velopack.Sources;

namespace DependencyExplorer.Desktop.Services;

/// <summary>Finds a newer release on GitHub, then downloads it and restarts the app after the user agrees.</summary>
internal static class Updater
{
    /// <param name="repositoryUrl">The GitHub repository that publishes the releases.</param>
    /// <param name="report">Shows the result in the notice bar.</param>
    /// <param name="beforeRestart">Runs just before the restart. The restart exits the process, so the window does not close normally.</param>
    public static async Task CheckAsync(string repositoryUrl, WindowDialogs dialogs, Action<Notice> report, Action beforeRestart)
    {
        try
        {
            // A pre-release build also accepts newer pre-releases. A stable build accepts only stable releases.
            var probe = new UpdateManager(new GithubSource(repositoryUrl, null, false));
            if (!probe.IsInstalled)
            {
                report(new(NoticeSeverity.Informational, "Updates need the installed app", "Install Refscope from the GitHub releases to get updates."));
                return;
            }
            var manager = probe.CurrentVersion?.IsPrerelease == true
                ? new UpdateManager(new GithubSource(repositoryUrl, null, true))
                : probe;
            if (await manager.CheckForUpdatesAsync() is not { } update)
            {
                report(new(NoticeSeverity.Success, "Refscope is up to date", $"Version {manager.CurrentVersion} is the latest release."));
                return;
            }
            var version = update.TargetFullRelease.Version.ToString();
            if (!await dialogs.ConfirmUpdateAsync(version)) return;
            report(new(NoticeSeverity.Informational, "Downloading the update", $"Refscope restarts when version {version} is ready."));
            await manager.DownloadUpdatesAsync(update);
            beforeRestart();
            manager.ApplyUpdatesAndRestart(update);
        }
        // GitHub answers 404 for a private repository and for a repository with no releases.
        catch (HttpRequestException error) when (error.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            report(new(NoticeSeverity.Informational, "No releases found", "The repository has no public releases yet."));
        }
        catch (Exception error)
        {
            report(new(NoticeSeverity.Error, "Cannot check for updates", error.Message));
        }
    }
}
