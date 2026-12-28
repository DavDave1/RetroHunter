using System;
using System.Collections.Generic;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RetroHunter.Services;

namespace RetroHunter.ViewModels;

public partial class PatchSelectViewModel : ViewModelBase, IDialogCloseRequest
{
    [ObservableProperty] private IEnumerable<FileInfo> _patches = [];

    [ObservableProperty] private FileInfo? _selectedPatch;

    public PatchSelectViewModel(IEnumerable<FileInfo> patches)
    {
        Patches = patches;
    }

    public PatchSelectViewModel()
    {
    }

    public event Action? CloseRequested;

    [RelayCommand]
    public void Save()
    {
        CloseRequested?.Invoke();
    }

    [RelayCommand]
    public void Discard()
    {
        SelectedPatch = null;
        CloseRequested?.Invoke();
    }
}
