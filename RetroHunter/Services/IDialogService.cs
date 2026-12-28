using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace RetroHunter.Services;

public interface IDialogCloseRequest
{
    event Action? CloseRequested;
}

public sealed record NewProjectDialogResult(bool WasCanceled, string ProjectFilePath, bool NewProject);

public sealed record RomSetGeneratorDialogOutcome(bool FinishedSuccessfully, RomSetGeneratorResult Result);

public interface IDialogService
{
    Task ShowErrorAsync(string title, string message);
    Task ShowInfoAsync(string title, string message);
    void CloseCurrentWindow();

    Task<NewProjectDialogResult> ShowNewProjectDialogAsync();
    Task<bool> ShowConfigureDialogAsync();
    Task<RomSetGeneratorDialogOutcome> ShowRomSetGeneratorDialogAsync();
    Task<FileInfo?> ShowPatchSelectDialogAsync(IEnumerable<FileInfo> patches);
}
