using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RetroHunter.Models;
using RetroHunter.Utils;

namespace RetroHunter.ViewModels;

public partial class RomViewModel : TreeViewItemModel
{
    private readonly MainViewModel _mainVm;

    public GameViewModel Parent;

    [ObservableProperty] private bool _isRomLinked;

    [ObservableProperty] private bool _isRomValid;

    [ObservableProperty] private Rom _rom;

    public RomViewModel(MainViewModel mainVm, GameViewModel parent, Rom rom)
    {
        Rom = rom;
        Title = rom.RaName;
        _mainVm = mainVm;
        Parent = parent;
        IsRomValid = _mainVm.RomStorage.Exists(Rom);
        IsRomLinked = Rom.RomFiles.Count > 0;
    }

    public bool HasPatch => Rom.PatchUrl != string.Empty;
    protected override bool CanCompress => true;

    [RelayCommand]
    private async Task ApplyPatch()
    {
        await _mainVm.ApplyPatch(this);
        IsRomValid = _mainVm.RomStorage.Exists(Rom);
        IsRomLinked = Rom.RomFiles.Count > 0;
        Parent.UpdateStatus();
    }

    [RelayCommand]
    private async Task Compress()
    {
        await _mainVm.Compress(Rom);
        IsRomValid = _mainVm.RomStorage.Exists(Rom);
        IsRomLinked = Rom.RomFiles.Count > 0;
        Parent.UpdateStatus();
    }

    [RelayCommand]
    private async Task OpenInExplorer()
    {
        var romDir = new FileInfo(_mainVm.RomStorage.GetAbsolutePath(Rom.RomFiles.First())).Directory;
        if (romDir != null) await App.MainWindow().Launcher.LaunchDirectoryInfoAsync(romDir);
    }

    [RelayCommand]
    private async Task DeleteRom()
    {
        try
        {
            Rom.RomFiles.ForEach(rf => FileUtils.MoveToTrash(_mainVm.RomStorage.GetAbsolutePath(rf)));
            Rom.RomFiles = [];
            IsRomLinked = false;
            IsRomValid = false;
            Parent.UpdateStatus();
            await _mainVm.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            await App.ShowError("Failed to delete ROM file", $"Failed to move ${Rom.RaName} to trash:\n${ex.Message}");
        }
    }
}