using RetroHunter.Models;
using RetroHunter.Persistence;
using RetroHunter.Services;
using static RetroHunter.Models.GameSystemData;

namespace RetroHunter.Tests.PersistenceTests;

public class DbContextPersistenceTests : IDisposable
{
    private readonly string _tempDir;

    public DbContextPersistenceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"RetroHunterDbContextTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    [Fact]
    public void DbContext_ImplementsIDbContext()
    {
        IDbContext context = new DbContext();
        var systems = context.GetSystems().ToList();
        Assert.NotEmpty(systems);
        Assert.Equal(systems.Count(s => s.IsChecked), context.GetCheckedSystems().Count());
    }

    [Fact]
    public async Task SaveChangesAsync_EmptyFilePath_ThrowsInvalidOperationException()
    {
        var context = new DbContext();
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task SaveChangesAsync_WritesAtomically_CreatesParentDir_AndLeavesNoTempFiles()
    {
        var nestedDir = Path.Combine(_tempDir, "nested", "db");
        var dbPath = Path.Combine(nestedDir, "project.json");

        var context = new DbContext();
        context.FilePath = dbPath;
        context.UserConfig.OutputRomsDirectory = _tempDir;
        context.UserConfig.DirStructureStyle = DirStructureStyle.EmuDeck;

        await context.SaveChangesAsync();

        Assert.True(File.Exists(dbPath));
        Assert.Empty(Directory.GetFiles(nestedDir, "*.tmp"));

        // Overwrite existing file and verify round-trip load.
        var system = context.GetSystems().Single(s => s.GameSystemType == GameSystemType.SuperNintendo);
        system.Games.Add(new Game
        {
            Name = "EarthBound",
            RaId = 42,
            Roms = [new Rom { Hash = "ebhash", RaName = "EarthBound (USA)" }]
        });

        await context.SaveChangesAsync();
        Assert.Empty(Directory.GetFiles(nestedDir, "*.tmp"));

        var reloaded = new DbContext();
        await reloaded.LoadModelAsync(dbPath, newProject: false);
        Assert.Equal(DirStructureStyle.EmuDeck, reloaded.UserConfig.DirStructureStyle);
        var reloadedSnes = reloaded.GetSystems().Single(s => s.GameSystemType == GameSystemType.SuperNintendo);
        var reloadedGame = Assert.Single(reloadedSnes.Games);
        Assert.Equal("EarthBound", reloadedGame.Name);
        Assert.Equal("ebhash", Assert.Single(reloadedGame.Roms).Hash);
    }

    [Fact]
    public async Task SaveChangesAsync_WhenTargetMoveFails_CleansUpTempFile()
    {
        // Point FilePath at an existing directory so File.Move(..., overwrite: true) fails.
        var targetDirPath = Path.Combine(_tempDir, "existing_dir");
        Directory.CreateDirectory(targetDirPath);

        var context = new DbContext { FilePath = targetDirPath };

        await Assert.ThrowsAnyAsync<Exception>(() => context.SaveChangesAsync());
        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));
        Assert.True(Directory.Exists(targetDirPath));
    }

    [Fact]
    public void GetRomsDictionary_WithDuplicateHashes_DoesNotThrowAndKeepsFirstRom()
    {
        var context = new DbContext();
        var snes = context.GetSystems().Single(s => s.GameSystemType == GameSystemType.SuperNintendo);
        var gba = context.GetSystems().Single(s => s.GameSystemType == GameSystemType.GameBoyAdvance);

        var firstRom = new Rom { Hash = "dup_hash", RaName = "First" };
        var secondRom = new Rom { Hash = "dup_hash", RaName = "Second" };
        var uniqueRom = new Rom { Hash = "unique_hash", RaName = "Unique" };

        snes.Games.Add(new Game { Name = "Game 1", Roms = [firstRom, uniqueRom] });
        gba.Games.Add(new Game { Name = "Game 2", Roms = [secondRom] });

        var dict = context.GetRomsDictionary();

        Assert.Equal(2, dict.Count);
        Assert.Same(firstRom, dict["dup_hash"]);
        Assert.Same(uniqueRom, dict["unique_hash"]);
    }

    [Fact]
    public void ValidateRoms_ClearsMissingRomFiles_AndPreservesExisting()
    {
        var context = new DbContext();
        context.UserConfig.OutputRomsDirectory = _tempDir;
        context.UserConfig.DirStructureStyle = DirStructureStyle.Retroachievements;

        var snes = context.GetSystems().Single(s => s.GameSystemType == GameSystemType.SuperNintendo);
        var game = new Game { Name = "Test" };
        var existingRom = new Rom { Hash = "h1", RaName = "Existing" };
        var missingRom = new Rom { Hash = "h2", RaName = "Missing" };
        game.Roms.Add(existingRom);
        game.Roms.Add(missingRom);
        snes.Games.Add(game);
        game.InitParents(snes.Root!, snes);

        var existingFile = existingRom.AddRomFile("exists.sfc", 1);
        var existingAbsPath = RomPathResolver.GetAbsolutePath(existingFile);
        Directory.CreateDirectory(Path.GetDirectoryName(existingAbsPath)!);
        File.WriteAllText(existingAbsPath, "ok");

        missingRom.AddRomFile("missing.sfc", 2);

        Assert.True(context.ValidateRoms());
        Assert.Single(existingRom.RomFiles);
        Assert.Empty(missingRom.RomFiles);
        Assert.False(context.ValidateRoms());
    }

    [Fact]
    public void DirStructureMigrator_SameStyle_IsNoOp()
    {
        IDirStructureMigrator migrator = new DirStructureMigrator();
        var config = new UserConfig
        {
            OutputRomsDirectory = _tempDir,
            DirStructureStyle = DirStructureStyle.EmuDeck
        };

        migrator.Migrate(config, [], DirStructureStyle.EmuDeck, DirStructureStyle.EmuDeck);
        Assert.Equal(DirStructureStyle.EmuDeck, config.DirStructureStyle);
    }

    [Fact]
    public void DirStructureMigrator_DelegatesFromDbContext()
    {
        var recording = new RecordingMigrator();
        var context = new DbContext(dirStructureMigrator: recording);
        context.UserConfig.DirStructureStyle = DirStructureStyle.Retroachievements;

        context.MigrateDirStructure(DirStructureStyle.Retroachievements, DirStructureStyle.EmuDeck);

        Assert.Equal(1, recording.CallCount);
        Assert.Equal(DirStructureStyle.Retroachievements, recording.OldStyle);
        Assert.Equal(DirStructureStyle.EmuDeck, recording.NewStyle);
    }

    private sealed class RecordingMigrator : IDirStructureMigrator
    {
        public int CallCount { get; private set; }
        public DirStructureStyle OldStyle { get; private set; }
        public DirStructureStyle NewStyle { get; private set; }

        public void Migrate(UserConfig userConfig, IEnumerable<GameSystem> systems, DirStructureStyle oldStyle,
            DirStructureStyle newStyle)
        {
            CallCount++;
            OldStyle = oldStyle;
            NewStyle = newStyle;
        }
    }
}