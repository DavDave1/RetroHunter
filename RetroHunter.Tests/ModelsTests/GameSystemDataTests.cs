using Microsoft.Extensions.Logging.Abstractions;
using RetroHunter.Models;
using RetroHunter.Services;
using static RetroHunter.Models.GameSystemData;

namespace RetroHunter.Tests.ModelsTests;

public class GameSystemDataTests
{
    [Fact]
    public void EveryGameSystemType_HasDescriptorAndNonEmptyMetadata()
    {
        var allTypes = Enum.GetValues<GameSystemType>();

        Assert.Equal(allTypes.Length, Descriptors.Count);

        foreach (var type in allTypes)
        {
            var descriptor = type.Descriptor();

            Assert.NotNull(descriptor);
            Assert.False(string.IsNullOrWhiteSpace(type.Name()), $"{type} has empty Name");
            Assert.False(
                string.IsNullOrWhiteSpace(type.FolderName(DirStructureStyle.Retroachievements)),
                $"{type} has empty RetroAchievements folder name");
            Assert.False(
                string.IsNullOrWhiteSpace(type.FolderName(DirStructureStyle.EmuDeck)),
                $"{type} has empty EmuDeck folder name");

            Assert.Equal(descriptor.Name, type.Name());
            Assert.Equal(descriptor.Company, type.Company());
            Assert.Equal(descriptor.IconUrl, type.IconUrl());
            Assert.Equal(descriptor.RetroAchievementsFolderName, type.FolderName(DirStructureStyle.Retroachievements));
            Assert.Equal(descriptor.EmuDeckFolderName, type.FolderName(DirStructureStyle.EmuDeck));
            Assert.Equal(descriptor.Extensions, type.Extensions());
            Assert.Equal(descriptor.RomSizeLimit, type.RomSizeLimit());
            Assert.Equal(descriptor.CompressionKind, type.GetCompressionKind());
        }
    }

    [Theory]
    [InlineData(GameSystemType.MasterSystem, "mastersystem")]
    [InlineData(GameSystemType.SegaCD, "segacd")]
    [InlineData(GameSystemType.Wasm4, "wasm4")]
    public void FixedEmuDeckFolderNames_MatchExpectedValues(GameSystemType type, string expectedFolderName)
    {
        Assert.Equal(expectedFolderName, type.FolderName(DirStructureStyle.EmuDeck));
    }

    [Fact]
    public void MagnavoxOdyssey2_HasCorrectedDisplayNameAndRaFolderName()
    {
        Assert.Equal("Magnavox Odyssey 2", GameSystemType.MagnavoxOdyssey2.Name());
        Assert.Equal("Magnavox Odyssey 2", GameSystemType.MagnavoxOdyssey2.FolderName(DirStructureStyle.Retroachievements));
    }

    [Fact]
    public void FolderName_EmuDeck_UnknownSystem_InterpolatesTypeInMessage()
    {
        const GameSystemType unknown = (GameSystemType)9999;

        var ex = Assert.Throws<Exception>(() => unknown.FolderName(DirStructureStyle.EmuDeck));

        Assert.Contains("9999", ex.Message);
        Assert.DoesNotContain("{type}", ex.Message);
    }

    [Fact]
    public void Extensions_ReturnsCopyWithoutMutatingDescriptor()
    {
        var extensions = GameSystemType.GameBoy.Extensions();
        var originalCount = extensions.Count;

        extensions.Add(".mutated");

        Assert.Equal(originalCount, GameSystemType.GameBoy.Extensions().Count);
        Assert.DoesNotContain(".mutated", GameSystemType.GameBoy.Descriptor().Extensions);
    }

    [Theory]
    [InlineData(GameSystemType.PcEngineCD, typeof(Chdman))]
    [InlineData(GameSystemType.PlayStation, typeof(Chdman))]
    [InlineData(GameSystemType.GameCube, typeof(DolphinTool))]
    [InlineData(GameSystemType.Wii, typeof(DolphinTool))]
    public void CompressServiceFactory_CreatesExpectedService(GameSystemType type, Type expectedServiceType)
    {
        var factory = new CompressServiceFactory(NullLoggerFactory.Instance);
        var rom = CreateRom(type);
        var settings = new RetroHunterSettings();

        var service = factory.CreateCompressService(settings, rom);

        Assert.IsType(expectedServiceType, service);
    }

    [Fact]
    public void CompressServiceFactory_ZipAndNoneSystems_ThrowDescriptiveErrors()
    {
        var factory = new CompressServiceFactory(NullLoggerFactory.Instance);
        var settings = new RetroHunterSettings();

        var zipEx = Assert.Throws<Exception>(() =>
            factory.CreateCompressService(settings, CreateRom(GameSystemType.GameBoy)));
        Assert.Contains("zip compression service not yet implemented", zipEx.Message);
        Assert.Contains(GameSystemType.GameBoy.Name(), zipEx.Message);

        var noneEx = Assert.Throws<Exception>(() =>
            factory.CreateCompressService(settings, CreateRom(GameSystemType.Sg1000)));
        Assert.Contains("compression service not available", noneEx.Message);
        Assert.Contains(GameSystemType.Sg1000.Name(), noneEx.Message);
    }

    private static Rom CreateRom(GameSystemType type)
    {
        var root = new Ra2DatModel();
        var system = new GameSystem(type);
        var game = new Game { Name = "Test Game" };
        var rom = new Rom { Hash = "abc", RaName = "Test Game" };

        game.Roms.Add(rom);
        system.Games.Add(game);
        root.Systems.Add(system);
        root.InitParents();

        return rom;
    }
}