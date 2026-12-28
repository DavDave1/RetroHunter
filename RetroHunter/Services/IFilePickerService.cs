using System.Collections.Generic;
using System.Threading.Tasks;

namespace RetroHunter.Services;

public sealed record FileTypeFilter(
    string Name,
    IReadOnlyList<string> Patterns,
    IReadOnlyList<string>? AppleUniformTypeIdentifiers = null,
    IReadOnlyList<string>? MimeTypes = null);

public sealed record FileOpenOptions(
    string Title,
    bool AllowMultiple = false,
    IReadOnlyList<FileTypeFilter>? FileTypeFilters = null,
    string? SuggestedFileName = null);

public sealed record FileSaveOptions(
    string Title,
    IReadOnlyList<FileTypeFilter>? FileTypeChoices = null,
    string? SuggestedFileName = null);

public sealed record FolderOpenOptions(
    string Title,
    bool AllowMultiple = false);

public interface IFilePickerService
{
    Task<string?> OpenFileAsync(FileOpenOptions options);
    Task<string?> SaveFileAsync(FileSaveOptions options);
    Task<string?> OpenFolderAsync(FolderOpenOptions options);
}
