using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RetroHunter.Persistence;
using RetroHunter.Services;

namespace RetroHunter.ViewModels;

public partial class RomSetGeneratorDialogViewModel
    : ViewModelBase, IProgress<RomSetGeneratorProgress>, IDialogCloseRequest
{
    private readonly IDialogService _dialogService;
    private readonly IRomSetGenerator _romSetGenerator;

    private CancellationTokenSource? _cancellationTokenSrc;

    [ObservableProperty] private string _currentFile = string.Empty;

    [ObservableProperty] private string _currentSystem = string.Empty;

    [ObservableProperty] private ObservableCollection<string> _exceptions = [];

    [ObservableProperty] private int _systemProgress;

    [ObservableProperty] private int _totalProgress;

    public RomSetGeneratorDialogViewModel(
        IDbContext context,
        IRomSetGenerator romSetGenerator,
        IDialogService dialogService)
    {
        _romSetGenerator = romSetGenerator;
        _dialogService = dialogService;
        var gamesCount = context.GetCheckedSystems().SelectMany(s => s.GetGamesMatchingFilter()).Count();

        CurrentSystem = $"Building set for {gamesCount} games";
    }

    public event Action? CloseRequested;

    public bool FinishedSuccesfully { get; private set; }

    public RomSetGeneratorResult Result { get; private set; } = new();

    public void Report(RomSetGeneratorProgress value)
    {
        var currentSystem = value.currentSystem;
        var currentFile = value.currentFile;
        var systemProgress = (int)value.systemProgress;
        var totalProgress = (int)value.totalProgress;
        var exceptionsSnapshot = value.exceptions.ToList();

        TreeViewItemModel.RunOnUIThread(() =>
        {
            CurrentSystem = currentSystem;
            CurrentFile = currentFile;
            SystemProgress = systemProgress;
            TotalProgress = totalProgress;
            if (exceptionsSnapshot.Count != Exceptions.Count || !Exceptions.SequenceEqual(exceptionsSnapshot))
                Exceptions = [.. exceptionsSnapshot];
        });
    }

    [RelayCommand]
    public async Task Cancel()
    {
        if (_cancellationTokenSrc != null)
            await _cancellationTokenSrc.CancelAsync();
        else
            CloseRequested?.Invoke();
    }

    [RelayCommand]
    public async Task Start()
    {
        _cancellationTokenSrc = new CancellationTokenSource();

        try
        {
            Result = await _romSetGenerator.GenerateSet(this, _cancellationTokenSrc.Token);
            FinishedSuccesfully = true;
        }
        catch (Exception ex)
        {
            await _dialogService.ShowErrorAsync("Rom Set Generation Failed", ex.Message);
            FinishedSuccesfully = false;
        }

        _cancellationTokenSrc.Dispose();
        _cancellationTokenSrc = null;
        CloseRequested?.Invoke();
    }
}
