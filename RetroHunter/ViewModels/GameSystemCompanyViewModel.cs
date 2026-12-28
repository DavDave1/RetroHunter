using System.Collections.Generic;
using System.Linq;
using RetroHunter.Models;

namespace RetroHunter.ViewModels;

public class GameSystemCompanyViewModel : TreeViewItemModel
{
    public GameSystemCompanyViewModel(IGameLibraryHost host, GameSystemCompany company, List<GameSystem> systems)
        : base(host.ImageLoader)
    {
        Company = company;
        Children = [.. systems.Select(s => new GameSystemViewModel(host, s))];
        IsChecked = Children.Any(c => c.IsChecked);
        Title = company.ToString();
    }

    public override string IconSrc => Company.IconUrl();

    public GameSystemCompany Company { get; }

    public void RefreshModel(List<GameSystem> systems)
    {
        for (var i = 0; i < Children.Count; i++) ((GameSystemViewModel)Children[i]).RefreshModel(systems[i]);
    }
}
