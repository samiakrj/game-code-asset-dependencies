namespace DependencyExplorer.Core.ViewModels;

/// <summary>Asks the user questions for the view models. The desktop window shows dialogs. Tests answer directly.</summary>
public interface IShellDialogs
{
    /// <summary>Asks for a project folder. Returns null when the user cancels.</summary>
    Task<string?> PickFolderAsync();

    /// <summary>Asks whether to install the exporter package. Returns true to install.</summary>
    Task<bool> ConfirmExporterInstallationAsync();

    /// <summary>Tells the user to close the Unity Editor before the next analysis.</summary>
    Task ShowCloseUnityAsync();

    /// <summary>Asks what to delete from the project. Returns null when the user cancels.</summary>
    Task<CleanupChoice?> AskCleanupAsync(string projectPath);
}

/// <summary>The items that the user selected for deletion.</summary>
public sealed record CleanupChoice(bool DeleteData, bool RemoveExporter);

/// <summary>A label and value in a details panel.</summary>
public sealed record DetailRow(string Label, string Value);

/// <summary>A titled group of detail rows, such as one reference site of an edge.</summary>
public sealed record DetailGroup(string Title, IReadOnlyList<DetailRow> Rows);

/// <summary>The kind of message that the notice bar shows.</summary>
public enum NoticeSeverity { Informational, Success, Warning, Error }

/// <summary>A message for the notice bar above the workspace.</summary>
public sealed record Notice(NoticeSeverity Severity, string Title, string Message);
