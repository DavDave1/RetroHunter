using RetroHunter.Models;
using RetroHunter.Persistence;
using RetroHunter.Services;
using static RetroHunter.Models.GameSystemData;

namespace RetroHunter.Tests.PersistenceTests;

public class DbContextDirMigrationTests : IDisposable
{
    private readonly string _tempDir;

    public DbContextDirMigrationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"RetroHunterTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    private DbContext CreateContext(DirStructureStyle style)
    {
        var context = new DbContext();
        context.UserConfig.OutputRomsDirectory = _tempDir;
        context.UserConfig.DirStructureStyle = style;
        return context;
    }

    private static Rom AddRomWithFiles(DbContext context, GameSystemType systemType, string gameTitle, params string[] relPaths)
    {
        var system = context.GetSystems().Single(s => s.GameSystemType == systemType);
        var game = new Game { Name = gameTitle };
        var rom = new Rom { Hash = Guid.NewGuid().ToString("N"), RaName = gameTitle };
        game.Roms.Add(rom);
        system.Games.Add(game);
        game.InitParents(system.Root!, system);

        foreach (var relPath in relPaths)
        {
            var rf = rom.AddRomFile(relPath, 1234);
            var fullPath = RomPathResolver.GetAbsolutePath(rf);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            File.WriteAllText(fullPath, relPath);
        }

        return rom;
    }

    [Fact]
    public void SwitchRetroAchievementsToEmuDeck_MovesDirsAndKeepsRomsLinked()
    {
        var context = CreateContext(DirStructureStyle.Retroachievements);

        var gbaRom = AddRomWithFiles(context, GameSystemType.GameBoyAdvance, "Metroid Fusion", "Metroid Fusion.gba");
        var snesRom = AddRomWithFiles(context, GameSystemType.SuperNintendo, "Chrono Trigger", "Chrono Trigger.sfc");
        var psxRom = AddRomWithFiles(context, GameSystemType.PlayStation, "FF7", "FF7/disc1.cue", "FF7/disc1.bin");
        var ndsRom = AddRomWithFiles(context, GameSystemType.NintendoDS, "Pokemon Platinum", "Pokemon Platinum.nds");
        var dsiRom = AddRomWithFiles(context, GameSystemType.NintendoDSi, "Shantae", "Shantae.nds");

        context.MigrateDirStructure(DirStructureStyle.Retroachievements, DirStructureStyle.EmuDeck);

        Assert.Equal(DirStructureStyle.EmuDeck, context.UserConfig.DirStructureStyle);
        Assert.False(context.ValidateRoms());

        Assert.True(RomStorageService.Default.Exists(gbaRom));
        Assert.True(RomStorageService.Default.Exists(snesRom));
        Assert.True(RomStorageService.Default.Exists(psxRom));
        Assert.True(RomStorageService.Default.Exists(ndsRom));
        Assert.True(RomStorageService.Default.Exists(dsiRom));

        Assert.Equal(Path.Combine(_tempDir, "gba", "Metroid Fusion.gba"), RomPathResolver.GetAbsolutePath(gbaRom.RomFiles[0]));
        Assert.Equal(Path.Combine(_tempDir, "snes", "Chrono Trigger.sfc"), RomPathResolver.GetAbsolutePath(snesRom.RomFiles[0]));
        Assert.Equal(Path.Combine(_tempDir, "psx", "FF7", "disc1.cue"), RomPathResolver.GetAbsolutePath(psxRom.RomFiles[0]));
        Assert.Equal(Path.Combine(_tempDir, "nds", "Pokemon Platinum.nds"), RomPathResolver.GetAbsolutePath(ndsRom.RomFiles[0]));
        Assert.Equal(Path.Combine(_tempDir, "nds", "Shantae.nds"), RomPathResolver.GetAbsolutePath(dsiRom.RomFiles[0]));

        Assert.False(Directory.Exists(Path.Combine(_tempDir, "Game Boy Advance")));
        Assert.False(Directory.Exists(Path.Combine(_tempDir, "PlayStation")));
        Assert.False(Directory.Exists(Path.Combine(_tempDir, "Nintendo DS")));
        Assert.False(Directory.Exists(Path.Combine(_tempDir, "Nintendo DSi")));
    }

    [Fact]
    public void SwitchEmuDeckToRetroAchievements_SplitsSharedNdsDirAndKeepsRomsLinked()
    {
        var context = CreateContext(DirStructureStyle.EmuDeck);

        var gbaRom = AddRomWithFiles(context, GameSystemType.GameBoyAdvance, "Metroid Fusion", "Metroid Fusion.gba");
        var snesRom = AddRomWithFiles(context, GameSystemType.SuperNintendo, "Chrono Trigger", "Chrono Trigger.sfc");
        var ndsRom = AddRomWithFiles(context, GameSystemType.NintendoDS, "Pokemon Platinum", "Pokemon Platinum.nds");
        var dsiRom = AddRomWithFiles(context, GameSystemType.NintendoDSi, "Shantae", "Shantae.nds");

        context.MigrateDirStructure(DirStructureStyle.EmuDeck, DirStructureStyle.Retroachievements);

        Assert.Equal(DirStructureStyle.Retroachievements, context.UserConfig.DirStructureStyle);
        Assert.False(context.ValidateRoms());

        Assert.True(RomStorageService.Default.Exists(gbaRom));
        Assert.True(RomStorageService.Default.Exists(snesRom));
        Assert.True(RomStorageService.Default.Exists(ndsRom));
        Assert.True(RomStorageService.Default.Exists(dsiRom));

        Assert.Equal(Path.Combine(_tempDir, "Game Boy Advance", "Metroid Fusion.gba"), RomPathResolver.GetAbsolutePath(gbaRom.RomFiles[0]));
        Assert.Equal(Path.Combine(_tempDir, "SNES", "Chrono Trigger.sfc"), RomPathResolver.GetAbsolutePath(snesRom.RomFiles[0]));
        Assert.Equal(Path.Combine(_tempDir, "Nintendo DS", "Pokemon Platinum.nds"), RomPathResolver.GetAbsolutePath(ndsRom.RomFiles[0]));
        Assert.Equal(Path.Combine(_tempDir, "Nintendo DSi", "Shantae.nds"), RomPathResolver.GetAbsolutePath(dsiRom.RomFiles[0]));

        Assert.False(Directory.Exists(Path.Combine(_tempDir, "gba")));
        Assert.False(Directory.Exists(Path.Combine(_tempDir, "nds")));
    }

    [Fact]
    public void SwitchStyle_WhenBothCaseVariantsExist_MergesDirectories()
    {
        if (!OperatingSystem.IsLinux())
            return;

        var context = CreateContext(DirStructureStyle.Retroachievements);
        var romInUpper = AddRomWithFiles(context, GameSystemType.SuperNintendo, "SMW", "SMW.sfc");

        var lowerDir = Path.Combine(_tempDir, "snes");
        Directory.CreateDirectory(lowerDir);
        var existingFile = Path.Combine(lowerDir, "Existing.sfc");
        File.WriteAllText(existingFile, "existing");

        context.MigrateDirStructure(DirStructureStyle.Retroachievements, DirStructureStyle.EmuDeck);

        Assert.False(context.ValidateRoms());
        Assert.True(RomStorageService.Default.Exists(romInUpper));
        Assert.True(File.Exists(existingFile));
        Assert.False(Directory.Exists(Path.Combine(_tempDir, "SNES")));
    }

    [Fact]
    public void SwitchStyle_WhenOutputDirMissing_UpdatesStyleWithoutThrowing()
    {
        var missingDir = Path.Combine(_tempDir, "does_not_exist");
        var context = new DbContext();
        context.UserConfig.OutputRomsDirectory = missingDir;
        context.UserConfig.DirStructureStyle = DirStructureStyle.Retroachievements;

        context.MigrateDirStructure(DirStructureStyle.Retroachievements, DirStructureStyle.EmuDeck);

        Assert.Equal(DirStructureStyle.EmuDeck, context.UserConfig.DirStructureStyle);
    }
}