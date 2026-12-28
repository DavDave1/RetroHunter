using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RetroHunter.Models;
using RetroHunter.Persistence;
using RetroHunter.Services;
using RetroHunter.Utils;

namespace RetroHunter.ViewModels;

public partial class ConfigureDialogViewModel : ViewModelBase, IDialogCloseRequest
{
    private readonly IDbContext _context;
    private readonly IDialogService _dialogService;
    private readonly IFilePickerService _filePickerService;
    private readonly IRaClient _raClient;
    private readonly ISettingsManager _settingsManager;

    [ObservableProperty] private string _chdmanExePath = string.Empty;

    [ObservableProperty] private string _dolphinToolExePath = string.Empty;

    [ObservableProperty] private string _inputRomsDirectory = string.Empty;

    [ObservableProperty] private string _outputRomsDirectory = string.Empty;

    [ObservableProperty] private string _raApiKey = string.Empty;

    [ObservableProperty] private DirStructureStyle _selectedDirStructureStyle;

    [ObservableProperty] private List<GameType> _selectedGameTypesFilter = [];

    [ObservableProperty] private string _userName = string.Empty;

    public ConfigureDialogViewModel(
        IRaClient raClient,
        IDbContext context,
        ISettingsManager settingsManager,
        IDialogService dialogService,
        IFilePickerService filePickerService)
    {
        _raClient = raClient;
        _context = context;
        _settingsManager = settingsManager;
        _dialogService = dialogService;
        _filePickerService = filePickerService;
        UserName = _settingsManager.Settings.RaName;
        RaApiKey = _settingsManager.Settings.RaApiKey;
        InputRomsDirectory = _context.UserConfig.InputRomsDirectory;
        OutputRomsDirectory = _context.UserConfig.OutputRomsDirectory;
        SelectedDirStructureStyle = _context.UserConfig.DirStructureStyle;
        SelectedGameTypesFilter = [.. _context.UserConfig.GameTypesFilter];
        ChdmanExePath = _settingsManager.Settings.ChdmanExePath;
        DolphinToolExePath = _settingsManager.Settings.DolphinToolExePath;
    }

    public event Action? CloseRequested;

    public static List<DirStructureStyle> DirStructureStylesList =>
        [DirStructureStyle.Retroachievements, DirStructureStyle.EmuDeck];

    public static List<GameType> GameTypesList => Enum.GetValues<GameType>().Order().ToList();

    public bool WasCanceled { get; private set; } = true;

    [RelayCommand]
    public void Save()
    {
        _settingsManager.Settings.RaName = UserName;
        _settingsManager.Settings.RaApiKey = RaApiKey;
        _settingsManager.Settings.ChdmanExePath = ChdmanExePath;
        _settingsManager.Settings.DolphinToolExePath = DolphinToolExePath;
        _context.UserConfig.InputRomsDirectory = InputRomsDirectory;
        _context.UserConfig.OutputRomsDirectory = OutputRomsDirectory;
        _context.UserConfig.DirStructureStyle = SelectedDirStructureStyle;
        _context.UserConfig.GameTypesFilter = [.. SelectedGameTypesFilter];

        WasCanceled = false;
        CloseRequested?.Invoke();
    }

    [RelayCommand]
    public void Discard()
    {
        WasCanceled = true;
        CloseRequested?.Invoke();
    }

    [RelayCommand]
    private async Task BrowseInputRomsDirectory()
    {
        var inputDir = await _filePickerService.OpenFolderAsync(new FolderOpenOptions(
            Title: "Pick Rom Input Folder",
            AllowMultiple: false));

        if (!string.IsNullOrEmpty(inputDir))
            InputRomsDirectory = inputDir;
    }

    [RelayCommand]
    private async Task BrowseOutputRomsDirectory()
    {
        var outputDir = await _filePickerService.OpenFolderAsync(new FolderOpenOptions(
            Title: "Pick Rom Output Folder",
            AllowMultiple: false));

        if (!string.IsNullOrEmpty(outputDir))
            OutputRomsDirectory = outputDir;
    }

    [RelayCommand]
    private async Task TestLogin()
    {
        var loginResult = await _raClient.TestLogin(UserName, RaApiKey);

        if (loginResult)
            await _dialogService.ShowInfoAsync("Login successful", "Login successful");
        else
            await _dialogService.ShowErrorAsync("Login failed",
                "Could not login with provided key, please make sure key is valid");
    }

    [RelayCommand]
    private async Task DetectChdman()
    {
        var chdmanPath = FindTool("chdman");
        if (string.IsNullOrEmpty(chdmanPath))
        {
            await _dialogService.ShowErrorAsync("Chdman not found", "Chdman not found in PATH");
        }
        else
        {
            await _dialogService.ShowInfoAsync("Chdman detected", $"Chdman found at {chdmanPath}");
            ChdmanExePath = chdmanPath;
        }
    }

    [RelayCommand]
    private async Task DetectDolphinTool()
    {
        var dolphinToolPath = FindTool("DolphinTool", "dolphin-tool");
        if (string.IsNullOrEmpty(dolphinToolPath))
        {
            await _dialogService.ShowErrorAsync("DolphinTool not found", "DolphinTool not found in PATH");
        }
        else
        {
            await _dialogService.ShowInfoAsync("DolphinTool detected", $"DolphinTool found at {dolphinToolPath}");
            DolphinToolExePath = dolphinToolPath;
        }
    }

    protected virtual string FindTool(params string[] executableNames)
    {
        return FileUtils.FindTool(executableNames);
    }
}
