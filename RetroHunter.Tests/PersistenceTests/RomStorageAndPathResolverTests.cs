using System.IO.Compression;
using System.IO.Hashing;
using RetroHunter.Models;
using RetroHunter.Services;
using static RetroHunter.Models.GameSystemData;

namespace RetroHunter.Tests.PersistenceTests;

public class RomStorageAndPathResolverTests : IDisposable
{
    private readonly string _tempDir;
    private readonly RomStorageService _storage = new();

    public RomStorageAndPathResolverTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"RetroHunterRomStorageTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    private (Ra2DatModel Root, GameSystem System, Game Game, Rom Rom) CreateHierarchy(
        GameSystemType systemType = GameSystemType.SuperNintendo,
        DirStructureStyle style = DirStructureStyle.Retroachievements)
    {
        var root = new Ra2DatModel
        {
            UserConfig = new UserConfig
            {
                OutputRomsDirectory = _tempDir,
                DirStructureStyle = style
            }
        };
        var system = new GameSystem(systemType);
        var game = new Game { Name = "Chrono Trigger" };
        var rom = new Rom { Hash = "abc123", RaName = "Chrono Trigger (USA)" };
        game.Roms.Add(rom);
        system.Games.Add(game);
        root.Systems.Add(system);
        root.InitParents();
        return (root, system, game, rom);
    }

    [Theory]
    [InlineData("game.zip", true)]
    [InlineData("game.ZIP", true)]
    [InlineData("game.Zip", true)]
    [InlineData("dir/game.zIp", true)]
    [InlineData("game.sfc", false)]
    [InlineData("game.zip.sfc", false)]
    [InlineData("", false)]
    public void IsCompressed_IsCaseInsensitive(string path, bool expected)
    {
        Assert.Equal(expected, RomPathResolver.IsCompressed(path));
        Assert.Equal(expected, _storage.IsCompressed(path));
        Assert.Equal(expected, _storage.IsCompressed(new RomFile { FilePath = path }));
    }

    [Fact]
    public void GetAbsolutePath_ResolvesRelativePathAgainstSystemDirectory()
    {
        var (_, system, _, rom) = CreateHierarchy(GameSystemType.SuperNintendo, DirStructureStyle.EmuDeck);
        var rf = rom.AddRomFile("Chrono Trigger.sfc", 1);

        var expectedBase = Path.Combine(_tempDir, system.GetDirName(DirStructureStyle.EmuDeck));
        var expectedAbs = Path.GetFullPath(Path.Combine(expectedBase, "Chrono Trigger.sfc"));

        Assert.Equal(expectedBase, RomPathResolver.GetBasePath(rf));
        Assert.Equal(expectedAbs, RomPathResolver.GetAbsolutePath(rf));
        Assert.Equal(expectedAbs, _storage.GetAbsolutePath(rf));
    }

    [Fact]
    public void GetAbsolutePath_WithoutParentHierarchy_ResolvesAbsoluteFilePath()
    {
        var absPath = Path.Combine(_tempDir, "standalone.sfc");
        var rf = new RomFile { FilePath = absPath };

        Assert.Equal(string.Empty, RomPathResolver.GetBasePath(rf));
        Assert.Equal(Path.GetFullPath(absPath), RomPathResolver.GetAbsolutePath(rf));
    }

    [Fact]
    public void Exists_HasValidRom_AndGetSize_ReflectFilesystemState()
    {
        var (_, _, game, rom) = CreateHierarchy();
        Assert.False(_storage.Exists(rom));
        Assert.False(_storage.HasValidRom(game));
        Assert.Equal(0, _storage.GetSize(rom));

        var rf1 = rom.AddRomFile("part1.bin", 1);
        var rf2 = rom.AddRomFile("part2.bin", 2);

        var abs1 = _storage.GetAbsolutePath(rf1);
        var abs2 = _storage.GetAbsolutePath(rf2);
        Directory.CreateDirectory(Path.GetDirectoryName(abs1)!);
        File.WriteAllBytes(abs1, new byte[10]);

        Assert.True(_storage.Exists(rf1));
        Assert.False(_storage.Exists(rf2));
        Assert.False(_storage.Exists(rom));
        Assert.False(_storage.HasValidRom(game));

        File.WriteAllBytes(abs2, new byte[25]);

        Assert.True(_storage.Exists(rom));
        Assert.True(_storage.HasValidRom(game));
        Assert.Equal(10, _storage.GetSize(rf1));
        Assert.Equal(25, _storage.GetSize(rf2));
        Assert.Equal(35, _storage.GetSize(rom));

        // Detached Rom returns false / 0.
        var detachedRom = new Rom { RomFiles = [rf1] };
        Assert.False(_storage.Exists(detachedRom));
        Assert.Equal(0, _storage.GetSize(detachedRom));
    }

    [Fact]
    public void Compress_CreatesZip_UpdatesFilePath_RemovesOriginal_AndOverwritesExistingZip()
    {
        var (_, _, _, rom) = CreateHierarchy();
        var rf = rom.AddRomFile("sub/game.sfc", 0);
        var originalPath = _storage.GetAbsolutePath(rf);
        var expectedZipPath = Path.ChangeExtension(originalPath, ".zip");
        var payload = "compress me rom payload"u8.ToArray();

        Directory.CreateDirectory(Path.GetDirectoryName(originalPath)!);
        File.WriteAllBytes(originalPath, payload);
        File.WriteAllBytes(expectedZipPath, "stale zip"u8.ToArray());

        _storage.Compress(rf);

        Assert.False(File.Exists(originalPath));
        Assert.True(File.Exists(expectedZipPath));
        Assert.Equal(Path.ChangeExtension("sub/game.sfc", ".zip"), rf.FilePath);
        Assert.True(_storage.IsCompressed(rf));

        using var archive = ZipFile.OpenRead(expectedZipPath);
        var entry = Assert.Single(archive.Entries);
        Assert.Equal("game.sfc", entry.Name);
        Assert.Equal(Crc32.HashToUInt32(payload), entry.Crc32);
    }

    [Fact]
    public async Task OpenStream_ReadsCompressedAndUncompressedFiles()
    {
        var (_, _, _, rom) = CreateHierarchy();
        var payload = "open stream test bytes"u8.ToArray();
        var rf = rom.AddRomFile("streamed.sfc", 0);
        var absPath = _storage.GetAbsolutePath(rf);
        Directory.CreateDirectory(Path.GetDirectoryName(absPath)!);
        await File.WriteAllBytesAsync(absPath, payload, TestContext.Current.CancellationToken);

        using (var uncompressed = _storage.OpenStream(rf))
        {
            Assert.Equal(Crc32.HashToUInt32(payload), await uncompressed.GetCrc32());
        }

        _storage.Compress(rf);
        using (var compressed = _storage.OpenStream(rf))
        {
            compressed.Open(RomFileStream.OpenMode.StreamCompressed);
            using var ms = new MemoryStream();
            await compressed.GetStream().CopyToAsync(ms, TestContext.Current.CancellationToken);
            Assert.Equal(payload, ms.ToArray());
        }
    }
}