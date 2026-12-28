using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using RetroHunter.Models;
using RetroHunter.Services;

namespace RetroHunter.Persistence;

public class DbContext : IDbContext
{
    private readonly IDirStructureMigrator _dirStructureMigrator;
    private readonly JsonSerializerOptions _options = new()
    {
        WriteIndented = true
    };

    private readonly IRomStorageService _romStorageService;

    private Ra2DatModel _model = new();

    public DbContext(IDirStructureMigrator? dirStructureMigrator = null, IRomStorageService? romStorageService = null)
    {
        _dirStructureMigrator = dirStructureMigrator ?? new DirStructureMigrator();
        _romStorageService = romStorageService ?? RomStorageService.Default;
        _model.InitGameSystems();
        _model.InitParents();
    }

    public UserConfig UserConfig
    {
        get => _model.UserConfig;
        set => _model.UserConfig = value;
    }

    public string FilePath { get; set; } = string.Empty;

    public IEnumerable<GameSystem> GetSystems()
    {
        return _model.Systems;
    }

    public IEnumerable<GameSystem> GetCheckedSystems()
    {
        return _model.Systems.Where(s => s.IsChecked);
    }

    public Dictionary<string, Rom> GetRomsDictionary()
    {
        var dictionary = new Dictionary<string, Rom>();
        foreach (var rom in _model.Systems.SelectMany(s => s.Games).SelectMany(g => g.Roms))
            dictionary.TryAdd(rom.Hash, rom);

        return dictionary;
    }

    public async Task LoadModelAsync(string modelFilePath, bool newProject)
    {
        FilePath = modelFilePath;

        if (Path.Exists(modelFilePath) && !newProject)
        {
            {
                await using var stream = File.OpenRead(modelFilePath);
                var model = await JsonSerializer.DeserializeAsync<Ra2DatModel>(stream);
                if (model != null) _model = model;
            }

            var modelChanged = _model.InitGameSystems();
            _model.InitParents();

            if (modelChanged) await SaveChangesAsync();
        }
    }

    public async Task SaveChangesAsync()
    {
        if (string.IsNullOrEmpty(FilePath)) throw new InvalidOperationException("Model file path not set");

        var fullPath = Path.GetFullPath(FilePath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var tempFilePath = Path.Combine(
            string.IsNullOrEmpty(directory) ? "." : directory,
            $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            await using (var fileStream = new FileStream(
                             tempFilePath,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             bufferSize: 4096,
                             useAsync: true))
            {
                await JsonSerializer.SerializeAsync(fileStream, _model, _options);
                await fileStream.FlushAsync();
            }

            File.Move(tempFilePath, fullPath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempFilePath))
            {
                try
                {
                    File.Delete(tempFilePath);
                }
                catch
                {
                    // Best-effort cleanup so the original exception is preserved.
                }
            }

            throw;
        }
    }

    public void SyncSystems(IEnumerable<GameSystem> raSystems)
    {
        foreach (var system in GetSystems())
        {
            var raSystem = raSystems.FirstOrDefault(raSys => raSys.Name == system.Name);
            if (raSystem != null) system.IconUrl = raSystem.IconUrl;
        }
    }

    public void SyncGames(IEnumerable<Game> raGames, GameSystem system)
    {
        var newGames = raGames.Where(rag => system.Games.All(g => g.RaId != rag.RaId));
        system.Games.AddRange(newGames);
        system.LastUpdate = DateTime.UtcNow;
    }

    public bool ValidateRoms()
    {
        var dataChanged = false;

        var roms = GetSystems()
            .SelectMany(s => s.Games)
            .SelectMany(g => g.Roms)
            .Where(r => r.RomFiles.Count > 0);

        foreach (var rom in roms)
            if (!_romStorageService.Exists(rom))
            {
                rom.RomFiles.Clear();
                dataChanged = true;
            }

        return dataChanged;
    }

    public void MigrateDirStructure(DirStructureStyle oldStyle, DirStructureStyle newStyle)
    {
        _dirStructureMigrator.Migrate(UserConfig, GetSystems(), oldStyle, newStyle);
    }
}