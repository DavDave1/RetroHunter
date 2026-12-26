using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using RetroHunter.Models;
using RetroHunter.Utils;

namespace RetroHunter.Persistence;

public class DbContext
{
    private readonly JsonSerializerOptions _options = new()
    {
        WriteIndented = true
    };

    private Ra2DatModel _model = new();

    public DbContext()
    {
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
        return _model.Systems.SelectMany(s => s.Games).SelectMany(g => g.Roms).ToDictionary(r => r.Hash, r => r);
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

            modelChanged |= MigrationFactory.ExecuteAll(_model);
            if (modelChanged) await SaveChangesAsync();
        }
    }

    public async Task SaveChangesAsync()
    {
        if (FilePath == string.Empty) throw new InvalidOperationException("Model file path not set");

        await using var fileStream = File.Create(FilePath);

        await JsonSerializer.SerializeAsync(fileStream, _model, _options);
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
            if (!rom.Exists())
            {
                rom.RomFiles.Clear();
                dataChanged = true;
            }

        return dataChanged;
    }

    public void MigrateDirStructure(DirStructureStyle oldStyle, DirStructureStyle newStyle)
    {
        if (oldStyle == newStyle) return;

        var outputDir = UserConfig.OutputRomsDirectory;
        if (!string.IsNullOrWhiteSpace(outputDir) && Directory.Exists(outputDir))
        {
            var systems = GetSystems().ToList();
            var oldDirCounts = systems
                .GroupBy(s => s.GetDirName(oldStyle), StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

            var existingDirNames = Directory.EnumerateDirectories(outputDir)
                .Select(Path.GetFileName)
                .Where(n => n != null)
                .Select(n => n!)
                .ToHashSet(StringComparer.Ordinal);

            // First pass: split shared source directories (e.g. EmuDeck "nds" -> "Nintendo DS" + "Nintendo DSi")
            // by moving each system's tracked ROM files into its target directory.
            foreach (var system in systems)
            {
                var oldDirName = system.GetDirName(oldStyle);
                var newDirName = system.GetDirName(newStyle);
                if (oldDirName == newDirName || oldDirCounts[oldDirName] <= 1) continue;

                if (!existingDirNames.Contains(oldDirName)) continue;

                var oldDirPath = Path.Combine(outputDir, oldDirName);
                var newDirPath = Path.Combine(outputDir, newDirName);

                MoveSystemRomFiles(system, oldDirPath, newDirPath);
                existingDirNames.Add(newDirName);
            }

            foreach (var (oldDirName, count) in oldDirCounts)
            {
                if (count <= 1 || !existingDirNames.Contains(oldDirName)) continue;

                var oldDirPath = Path.Combine(outputDir, oldDirName);
                var oldDirInfo = new DirectoryInfo(oldDirPath);
                oldDirInfo.CleanEmptySubdirs();
                if (oldDirInfo.IsEmptyRecursive())
                {
                    oldDirInfo.Delete(true);
                    existingDirNames.Remove(oldDirName);
                }
            }

            // Second pass: rename unique source directories or merge when target already exists
            // (e.g. "Nintendo DS" + "Nintendo DSi" -> "nds", or case-only renames like "SNES" <-> "snes").
            foreach (var system in systems)
            {
                var oldDirName = system.GetDirName(oldStyle);
                var newDirName = system.GetDirName(newStyle);
                if (oldDirName == newDirName || oldDirCounts[oldDirName] > 1) continue;

                if (!existingDirNames.Contains(oldDirName)) continue;

                var oldDirPath = Path.Combine(outputDir, oldDirName);
                var newDirPath = Path.Combine(outputDir, newDirName);
                var isCaseOnlyRename = string.Equals(oldDirName, newDirName, StringComparison.OrdinalIgnoreCase);

                if (existingDirNames.Contains(newDirName))
                {
                    MergeDirectory(oldDirPath, newDirPath);
                    existingDirNames.Remove(oldDirName);
                }
                else if (isCaseOnlyRename)
                {
                    var tempDirPath = FileUtils.UniquePath(Path.Combine(outputDir, $".tmp_{Guid.NewGuid():N}"));
                    Directory.Move(oldDirPath, tempDirPath);
                    Directory.Move(tempDirPath, newDirPath);
                    existingDirNames.Remove(oldDirName);
                    existingDirNames.Add(newDirName);
                }
                else
                {
                    Directory.Move(oldDirPath, newDirPath);
                    existingDirNames.Remove(oldDirName);
                    existingDirNames.Add(newDirName);
                }
            }
        }

        UserConfig.DirStructureStyle = newStyle;
    }

    private static void MoveSystemRomFiles(GameSystem system, string oldDirPath, string newDirPath)
    {
        var romFiles = system.Games
            .SelectMany(g => g.Roms)
            .SelectMany(r => r.RomFiles);

        foreach (var romFile in romFiles)
        {
            var sourcePath = Path.Combine(oldDirPath, romFile.FilePath);
            if (!File.Exists(sourcePath)) continue;

            var destPath = Path.Combine(newDirPath, romFile.FilePath);
            var destDir = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);

            if (!File.Exists(destPath)) File.Move(sourcePath, destPath);
        }
    }

    private static void MergeDirectory(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);

        foreach (var filePath in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var relativePath = Path.GetRelativePath(sourceDir, filePath);
            var destFilePath = Path.Combine(destDir, relativePath);
            var destFileDir = Path.GetDirectoryName(destFilePath);
            if (!string.IsNullOrEmpty(destFileDir)) Directory.CreateDirectory(destFileDir);

            if (!File.Exists(destFilePath)) File.Move(filePath, destFilePath);
        }

        var sourceDirInfo = new DirectoryInfo(sourceDir);
        sourceDirInfo.CleanEmptySubdirs();
        if (sourceDirInfo.IsEmptyRecursive()) sourceDirInfo.Delete(true);
    }
}