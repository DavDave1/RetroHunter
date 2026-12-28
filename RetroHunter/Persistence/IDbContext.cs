using System.Collections.Generic;
using System.Threading.Tasks;
using RetroHunter.Models;

namespace RetroHunter.Persistence;

public interface IDbContext
{
    UserConfig UserConfig { get; set; }
    string FilePath { get; set; }
    IEnumerable<GameSystem> GetSystems();
    IEnumerable<GameSystem> GetCheckedSystems();
    Dictionary<string, Rom> GetRomsDictionary();
    Task LoadModelAsync(string modelFilePath, bool newProject);
    Task SaveChangesAsync();
    void SyncSystems(IEnumerable<GameSystem> raSystems);
    void SyncGames(IEnumerable<Game> raGames, GameSystem system);
    bool ValidateRoms();
    void MigrateDirStructure(DirStructureStyle oldStyle, DirStructureStyle newStyle);
}