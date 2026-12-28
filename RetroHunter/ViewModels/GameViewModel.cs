using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using RetroHunter.Models;

namespace RetroHunter.ViewModels;

public partial class GameViewModel : ViewModelBase
{
    private readonly IGameLibraryHost? _host;

    [ObservableProperty] private bool _atLeastOneLinkedRom;

    [ObservableProperty] private Bitmap? _gameIcon;

    [ObservableProperty] private string _gameTypes = "";

    [ObservableProperty] private ObservableCollection<RomViewModel> _roms = [];

    [ObservableProperty] private Bitmap? _statusIcon;

    [ObservableProperty] private string? _toolTipText;

    public GameViewModel(IGameLibraryHost host, Game game)
    {
        Game = game;
        _host = host;
        Roms = [.. Game.Roms.Select(r => new RomViewModel(host, r, UpdateStatus)).OrderBy(r => r.Title)];
        GameTypes = GameTypesToString();
        ToolTipText = "";
        UpdateStatus();
    }

    public GameViewModel()
    {
        Game = new Game();
    }

    public Game Game { get; }

    public int ValidRomsCount { get; private set; }

    public async Task LoadDetails(CancellationToken ct)
    {
        if (_host == null)
            return;

        var roms = Game.Roms.Select(r => new RomViewModel(_host, r, UpdateStatus)).OrderBy(r => r.Title).ToList();

        await TreeViewItemModel.RunOnUIThreadAsync(() =>
        {
            if (ct.IsCancellationRequested)
                return;

            Roms = [.. roms];
            UpdateStatus();
        });

        await LoadGameIcon(ct);
    }

    private async Task LoadGameIcon(CancellationToken ct)
    {
        if (_host == null || string.IsNullOrWhiteSpace(Game.IconUrl))
            return;

        try
        {
            var icon = await _host.ImageLoader.LoadFromWeb(new Uri(Game.IconUrl), ct);
            if (!ct.IsCancellationRequested && icon != null)
                await TreeViewItemModel.RunOnUIThreadAsync(() =>
                {
                    if (!ct.IsCancellationRequested)
                        GameIcon = icon;
                });
        }
        catch (OperationCanceledException)
        {
            // Selection changed while downloading icon; ignore.
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to load icon for {Game.Name}: {ex.Message}");
        }
    }

    public void UpdateStatus()
    {
        TreeViewItemModel.RunOnUIThread(() =>
        {
            ValidRomsCount = Roms.Sum(rvm => rvm.IsRomValid ? 1 : 0);
            AtLeastOneLinkedRom = Roms.Sum(rvm => rvm.IsRomLinked ? 1 : 0) > 0;

            string iconSrc;
            if (!AtLeastOneLinkedRom)
            {
                iconSrc = "avares://RetroHunter/Assets/error.png";
                ToolTipText = "No roms are linked to this game";
            }
            else if (ValidRomsCount == 0)
            {
                iconSrc = "avares://RetroHunter/Assets/warning.png";
                ToolTipText = "Roms are linked, but rom files are missing at linked path";
            }
            else
            {
                iconSrc = "avares://RetroHunter/Assets/check.png";
                ToolTipText = null;
            }

            StatusIcon = TreeViewItemModel.GetCachedResourceBitmap(iconSrc, _host?.ImageLoader);
        });
    }

    private string GameTypesToString()
    {
        return string.Join("", Game.GameTypes.Select(t => $"[{t}]").Order());
    }
}
