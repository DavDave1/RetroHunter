using System.Collections.Generic;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace RetroHunter.ViewModels;

public partial class PatchSelectViewModel : ViewModelBase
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

    [RelayCommand]
    public void Save()
    {
        App.CurrentWindow().Close();
    }

    [RelayCommand]
    public void Discard()
    {
        SelectedPatch = null;
        App.CurrentWindow().Close();
    }
}