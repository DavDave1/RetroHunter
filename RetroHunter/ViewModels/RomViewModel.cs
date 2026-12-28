using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RetroHunter.Models;
using RetroHunter.Utils;

namespace RetroHunter.ViewModels;

public partial class RomViewModel : TreeViewItemModel
{
    private readonly IRomItemHost _host;
    private readonly Action? _onStatusChanged;

    [ObservableProperty] private bool _isRomLinked;

    [ObservableProperty] private bool _isRomValid;

    [ObservableProperty] private Rom _rom;

    public RomViewModel(IRomItemHost host, Rom rom, Action? onStatusChanged = null)
    {
        _host = host;
        _onStatusChanged = onStatusChanged;
        Rom = rom;
        Title = rom.RaName;
        IsRomValid = _host.RomStorage.Exists(Rom);
        IsRomLinked = Rom.RomFiles.Count > 0;
    }

    public bool HasPatch => Rom.PatchUrl != string.Empty;
    protected override bool CanCompress => true;

    [RelayCommand]
    private async Task ApplyPatch()
    {
        await _host.ApplyPatchAsync(Rom);
        RefreshRomStatus();
    }

    [RelayCommand]
    private async Task Compress()
    {
        await _host.CompressRomAsync(Rom);
        RefreshRomStatus();
    }

    [RelayCommand]
    private async Task OpenInExplorer()
    {
        if (Rom.RomFiles.Count == 0)
            return;

        var romDir = new FileInfo(_host.RomStorage.GetAbsolutePath(Rom.RomFiles.First())).Directory;
        if (romDir != null)
            await _host.LauncherService.OpenDirectoryAsync(romDir);
    }

    [RelayCommand]
    private async Task DeleteRom()
    {
        try
        {
            foreach (var rf in Rom.RomFiles)
                FileUtils.MoveToTrash(_host.RomStorage.GetAbsolutePath(rf));
            Rom.RomFiles = [];
            IsRomLinked = false;
            IsRomValid = false;
            _onStatusChanged?.Invoke();
            await _host.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            await _host.DialogService.ShowErrorAsync("Failed to delete ROM file",
                $"Failed to move {Rom.RaName} to trash:\n{ex.Message}");
        }
    }

    private void RefreshRomStatus()
    {
        IsRomValid = _host.RomStorage.Exists(Rom);
        IsRomLinked = Rom.RomFiles.Count > 0;
        _onStatusChanged?.Invoke();
    }
}
