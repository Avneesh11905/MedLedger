using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;

namespace MedLedger.Desktop.Helpers;

public interface IFileDialogService
{
    Task<string?> PickOpenFileAsync(string title, string description, params string[] patterns);
    Task<string?> PickSaveFileAsync(string title, string suggestedFileName, string defaultExtension, string description, params string[] patterns);
    Task<string?> PickFolderAsync(string title);
}

public sealed class AvaloniaFileDialogService : IFileDialogService
{
    private static IStorageProvider? GetProvider()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            return desktop.MainWindow?.StorageProvider;
        return null;
    }

    public async Task<string?> PickOpenFileAsync(string title, string description, params string[] patterns)
    {
        var provider = GetProvider();
        if (provider is null) return null;

        var files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(description) { Patterns = patterns }]
        });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    public async Task<string?> PickSaveFileAsync(string title, string suggestedFileName, string defaultExtension, string description, params string[] patterns)
    {
        var provider = GetProvider();
        if (provider is null) return null;

        var file = await provider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedFileName,
            DefaultExtension = defaultExtension,
            ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType(description) { Patterns = patterns }]
        });
        return file?.TryGetLocalPath();
    }

    public async Task<string?> PickFolderAsync(string title)
    {
        var provider = GetProvider();
        if (provider is null) return null;

        var folders = await provider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false
        });
        return folders.FirstOrDefault()?.TryGetLocalPath();
    }
}
