using System.Linq;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;

namespace RetroHunter.Services;

public sealed class AvaloniaFilePickerService : IFilePickerService
{
    public async Task<string?> OpenFileAsync(FileOpenOptions options)
    {
        var window = AvaloniaWindowProvider.GetCurrentWindow();
        if (window == null)
            return null;

        var result = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = options.Title,
            AllowMultiple = options.AllowMultiple,
            SuggestedFileName = options.SuggestedFileName,
            FileTypeFilter = options.FileTypeFilters?.Select(ToAvaloniaFileType).ToList()
        });

        return result.FirstOrDefault()?.Path.LocalPath;
    }

    public async Task<string?> SaveFileAsync(FileSaveOptions options)
    {
        var window = AvaloniaWindowProvider.GetCurrentWindow();
        if (window == null)
            return null;

        var result = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = options.Title,
            SuggestedFileName = options.SuggestedFileName,
            FileTypeChoices = options.FileTypeChoices?.Select(ToAvaloniaFileType).ToList()
        });

        return result?.Path.LocalPath;
    }

    public async Task<string?> OpenFolderAsync(FolderOpenOptions options)
    {
        var window = AvaloniaWindowProvider.GetCurrentWindow();
        if (window == null)
            return null;

        var result = await window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = options.Title,
            AllowMultiple = options.AllowMultiple
        });

        return result.FirstOrDefault()?.Path.LocalPath;
    }

    private static FilePickerFileType ToAvaloniaFileType(FileTypeFilter filter) => new(filter.Name)
    {
        Patterns = filter.Patterns,
        AppleUniformTypeIdentifiers = filter.AppleUniformTypeIdentifiers,
        MimeTypes = filter.MimeTypes
    };
}
