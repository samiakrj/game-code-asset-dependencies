using System.Reflection;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using DependencyExplorer.Core.ViewModels;

namespace DependencyExplorer.Desktop.Services;

/// <summary>Shows the questions of the view models as modal windows over <paramref name="owner"/>.</summary>
/// <remarks>The dialogs are windows, not overlays: the graph web view hides any control drawn on top of it.</remarks>
public sealed class WindowDialogs(Window owner) : IShellDialogs
{
    public async Task<string?> PickFolderAsync()
    {
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new() { Title = "Choose Unity project root", AllowMultiple = false });
        return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
    }

    public Task<bool> ConfirmExporterInstallationAsync()
    {
        var (dialog, install) = Create("Required Unity package is missing",
            $"Refscope needs the {ExplorerViewModel.ExporterPackageName} package to analyze this project. Install it now?",
            "Install package", "Cancel");
        install.Click += (_, _) => dialog.Close(true);
        return dialog.ShowDialog<bool>(owner);
    }

    public Task ShowCloseUnityAsync()
    {
        var (dialog, ok) = Create("Unity must be closed", "Please save your work, close the Unity Editor, then click Analyze again.", "OK");
        ok.Click += (_, _) => dialog.Close();
        return dialog.ShowDialog(owner);
    }

    /// <summary>Names each folder that the clean up deletes. Enables Delete only after the user selects an item.</summary>
    public Task<CleanupChoice?> AskCleanupAsync(string projectPath)
    {
        var data = new CheckBox { Content = "Delete saved graphs and cache" };
        var exporter = new CheckBox { Content = "Remove the exporter package" };
        var (dialog, delete) = Create("Clean up project", "Select what to delete. Close the project in Unity first.", "Delete", "Cancel",
            data,
            Detail(Path.Combine(projectPath, "Library", "CodeGraphExtractor"),
                "The saved graphs, snapshots, and Editor bridge files. The API also forgets its cached Roslyn results."),
            exporter,
            Detail(Path.Combine(projectPath, "Packages", ExplorerViewModel.ExporterPackageName),
                "Only a copy that the API installed. Remove a package that Packages/manifest.json declares in Unity Package Manager."));
        delete.IsEnabled = false;
        void Update(object? sender, EventArgs args) => delete.IsEnabled = data.IsChecked == true || exporter.IsChecked == true;
        data.IsCheckedChanged += Update;
        exporter.IsCheckedChanged += Update;
        delete.Click += (_, _) => dialog.Close(new CleanupChoice(data.IsChecked == true, exporter.IsChecked == true));
        return dialog.ShowDialog<CleanupChoice?>(owner);
    }

    public Task<bool> ConfirmUpdateAsync(string version)
    {
        var (dialog, install) = Create("Update available",
            $"Refscope {version} is available. Download it and restart now? A running analysis stops.", "Update and restart", "Later");
        install.Click += (_, _) => dialog.Close(true);
        return dialog.ShowDialog<bool>(owner);
    }

    /// <summary>Shows the version, the license, and links to the repository.</summary>
    /// <param name="repositoryUrl">The repository root, with a final slash.</param>
    public Task ShowAboutAsync(string repositoryUrl)
    {
        // The informational version ends with the full commit SHA. The short SHA is enough to find the commit.
        var version = typeof(WindowDialogs).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        if (version.IndexOf('+') is var plus and >= 0 && version.Length > plus + 8) version = version[..(plus + 8)];
        Control Link(string text, string path) => new HyperlinkButton { Content = text, NavigateUri = new Uri(repositoryUrl + path), Padding = new(0) };
        var links = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
        links.Children.AddRange([Link("Repository", ""), Link("License", "blob/main/LICENSE"),
            Link("Third-party notices", "blob/main/THIRD-PARTY-NOTICES.md")]);
        var (dialog, ok) = Create("About Refscope",
            $"Refscope {version}\nDependency explorer for game projects.\nLicensed under the Apache License 2.0.", "OK", null, links);
        ok.Click += (_, _) => dialog.Close();
        return dialog.ShowDialog(owner);
    }

    /// <summary>Creates a modal dialog. Its cancel button closes it without a result.</summary>
    /// <remarks>With a cancel button, the dialog focuses it, so Enter does not accept by accident.</remarks>
    private static (Window Dialog, Button Accept) Create(string title, string text, string accept, string? cancel = null,
        params Control[] content)
    {
        var dialog = new Window
        {
            Title = title, Width = 480, SizeToContent = SizeToContent.Height, CanResize = false, CanMinimize = false, CanMaximize = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var acceptButton = new Button { Content = accept, IsDefault = cancel is null, Classes = { "accent" } };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        buttons.Children.Add(acceptButton);
        var focused = acceptButton;
        if (cancel is not null)
        {
            focused = new Button { Content = cancel, IsCancel = true };
            focused.Click += (_, _) => dialog.Close();
            buttons.Children.Add(focused);
        }
        var panel = new StackPanel { Margin = new(20), Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        panel.Children.AddRange(content);
        panel.Children.Add(buttons);
        dialog.Content = panel;
        dialog.Opened += (_, _) => focused.Focus();
        return (dialog, acceptButton);
    }

    private static TextBlock Detail(string folder, string description) => new()
    {
        Text = $"{folder}{Path.DirectorySeparatorChar}\n{description}", TextWrapping = TextWrapping.Wrap, Margin = new(28, -6, 0, 4),
        Classes = { "muted", "caption" }
    };
}
