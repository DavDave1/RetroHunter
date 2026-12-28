using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using RetroHunter.Models;

namespace RetroHunter.ViewModels;

public partial class GameSystemViewModel : TreeViewItemModel
{
    private readonly IGameLibraryHost _host;

    [ObservableProperty] private ObservableCollection<GameViewModel> _games = [];

    public GameSystemViewModel(IGameLibraryHost host, GameSystem gameSystem)
        : base(host.ImageLoader)
    {
        _host = host;
        GameSystem = gameSystem;
        RefreshModel(gameSystem);
    }

    public GameSystem GameSystem { get; private set; }

    public override string IconSrc => GameSystem.GameSystemType.IconUrl();

    protected override void OnItemChecked(bool value)
    {
        GameSystem.IsChecked = value;
    }

    public void RefreshModel(GameSystem system)
    {
        GameSystem = system;
        IsChecked = GameSystem.IsChecked;

        Games =
        [
            .. GameSystem
                .GetGamesMatchingFilter()
                .OrderBy(g => g.Name)
                .Select(g => new GameViewModel(_host, g))
        ];

        Title = GameSystem.Games.Count == 0
            ? GameSystem.Name
            : $"{GameSystem.Name} ({GetValidGamesCount()} / {Games.Count})";
    }

    private int GetValidGamesCount()
    {
        return Games.Count(g => _host.RomStorage.HasValidRom(g.Game));
    }
}
