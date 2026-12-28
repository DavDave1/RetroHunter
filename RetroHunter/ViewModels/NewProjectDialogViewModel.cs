using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RetroHunter.Services;

namespace RetroHunter.ViewModels;

public partial class NewProjectDialogViewModel(
    ISettingsManager settingsManager,
    IFilePickerService filePickerService) : ViewModelBase, IDialogCloseRequest
{
    private static readonly FileTypeFilter RetroHunterDb = new(
        Name: "RetroHunter DB",
        Patterns: ["*.json"],
        AppleUniformTypeIdentifiers: ["public.json"],
        MimeTypes: ["json/*"]);

    [ObservableProperty] private bool _newProject;

    [ObservableProperty] private string _projectFilePath = "";

    [ObservableProperty] private bool _wasCanceled = true;

    public event Action? CloseRequested;

    [RelayCommand]
    private async Task OpenExisting()
    {
        var opts = new FileOpenOptions(
            Title: "Open RetroHunter DB file",
            AllowMultiple: false,
            FileTypeFilters: [RetroHunterDb],
            SuggestedFileName: "RetroHunter.json");

        var dbFile = await filePickerService.OpenFileAsync(opts);
        if (!string.IsNullOrEmpty(dbFile))
        {
            await UpdateLatestProjectPath(dbFile);
            CloseRequested?.Invoke();
        }
    }

    [RelayCommand]
    private async Task CreateNew()
    {
        var opts = new FileSaveOptions(
            Title: "Create RetroHunter DB file",
            FileTypeChoices: [RetroHunterDb],
            SuggestedFileName: "RetroHunter.json");

        var dbFile = await filePickerService.SaveFileAsync(opts);
        if (!string.IsNullOrEmpty(dbFile))
        {
            NewProject = true;
            await UpdateLatestProjectPath(dbFile);
            CloseRequested?.Invoke();
        }
    }

    [RelayCommand]
    private void OpenLatest()
    {
        ProjectFilePath = settingsManager.Settings.LatestDbPath;
        if (ProjectFilePath != string.Empty)
        {
            WasCanceled = false;
            CloseRequested?.Invoke();
        }
    }

    private async Task UpdateLatestProjectPath(string path)
    {
        ProjectFilePath = path;
        WasCanceled = false;
        settingsManager.Settings.LatestDbPath = ProjectFilePath;
        await settingsManager.Save();
    }
}
