using System.IO.Compression;
using System.IO.Hashing;
using System.Security.Cryptography;
using System.Text;
using RetroHunter.Models;
using RetroHunter.Persistence;
using RetroHunter.Services;
using static RetroHunter.Models.GameSystemData;

namespace RetroHunter.Tests.ServicesTests;

public class RomSetGeneratorTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _inputDir;
    private readonly string _outputDir;

    public RomSetGeneratorTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"RetroHunterRomSetGenTests_{Guid.NewGuid():N}");
        _inputDir = Path.Combine(_tempDir, "input");
        _outputDir = Path.Combine(_tempDir, "output");
        Directory.CreateDirectory(_inputDir);
        Directory.CreateDirectory(_outputDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    private DbContext CreateContext(DirStructureStyle style = DirStructureStyle.Retroachievements, bool checkAll = false)
    {
        var context = new DbContext();
        context.UserConfig.InputRomsDirectory = _inputDir;
        context.UserConfig.OutputRomsDirectory = _outputDir;
        context.UserConfig.DirStructureStyle = style;
        foreach (var system in context.GetSystems()) system.IsChecked = checkAll;
        return context;
    }

    private RomSetGenerator CreateGenerator(DbContext context)
    {
        var settingsPath = Path.Combine(_tempDir, "settings.json");
        return new RomSetGenerator(context, new MatcherFactory(), new SettingsManager(null, settingsPath));
    }

    private static Rom AddRom(DbContext context, GameSystemType systemType, string gameTitle, string hash,
        string raName = "")
    {
        var system = context.GetSystems().Single(s => s.GameSystemType == systemType);
        system.IsChecked = true;
        var game = new Game { Name = gameTitle };
        var rom = new Rom { Hash = hash, RaName = string.IsNullOrEmpty(raName) ? gameTitle : raName };
        game.Roms.Add(rom);
        system.Games.Add(game);
        game.InitParents(system.Root!, system);
        return rom;
    }

    private static string Md5Hex(string text)
    {
        return Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(text)));
    }

    [Fact]
    public async Task PrepareDirs_MovesUnlinkedFileIntoInputSubdirWithoutMissingSeparator()
    {
        var context = CreateContext(DirStructureStyle.Retroachievements, checkAll: false);
        var snesDirName = context.GetSystems().Single(s => s.GameSystemType == GameSystemType.SuperNintendo)
            .GetDirName(DirStructureStyle.Retroachievements);

        var outputSnesDir = Path.Combine(_outputDir, snesDirName);
        Directory.CreateDirectory(outputSnesDir);
        var orphanPath = Path.Combine(outputSnesDir, "orphan.sfc");
        await File.WriteAllTextAsync(orphanPath, "orphan-data", TestContext.Current.CancellationToken);

        var generator = CreateGenerator(context);
        var progress = new RecordingProgress();

        var result = await generator.GenerateSet(progress, TestContext.Current.CancellationToken);

        Assert.Equal(1, result.RemovedRoms);
        Assert.False(File.Exists(orphanPath));

        var movedPath = Path.Combine(_inputDir, snesDirName, "orphan.sfc");
        Assert.True(File.Exists(movedPath));
        Assert.Equal("orphan-data", await File.ReadAllTextAsync(movedPath, TestContext.Current.CancellationToken));

        // Regression guard for missing path separator: "${inDirInfo.FullName}{file.Directory?.Name}"
        var badSiblingPath = _inputDir + snesDirName;
        Assert.False(Directory.Exists(badSiblingPath));
    }

    [Fact]
    public async Task PrepareDirs_MovesUnexpectedDirectoryToInputAndHandlesCollision()
    {
        var context = CreateContext(DirStructureStyle.Retroachievements, checkAll: false);

        var unexpectedOutDir = Path.Combine(_outputDir, "UnexpectedDir");
        Directory.CreateDirectory(unexpectedOutDir);
        await File.WriteAllTextAsync(Path.Combine(unexpectedOutDir, "stray.txt"), "stray",
            TestContext.Current.CancellationToken);

        var existingInDir = Path.Combine(_inputDir, "UnexpectedDir");
        Directory.CreateDirectory(existingInDir);
        await File.WriteAllTextAsync(Path.Combine(existingInDir, "existing.txt"), "existing",
            TestContext.Current.CancellationToken);

        var generator = CreateGenerator(context);
        var progress = new RecordingProgress();

        await generator.GenerateSet(progress, TestContext.Current.CancellationToken);

        Assert.False(Directory.Exists(unexpectedOutDir));
        Assert.True(File.Exists(Path.Combine(existingInDir, "existing.txt")));
        var collidedMovedFile = Path.Combine(_inputDir, "UnexpectedDir (0)", "stray.txt");
        Assert.True(File.Exists(collidedMovedFile));
        Assert.Equal("stray", await File.ReadAllTextAsync(collidedMovedFile, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task PrepareDirs_MovesUnlinkedFileWithCollisionUsingUniquePath()
    {
        var context = CreateContext(DirStructureStyle.Retroachievements, checkAll: false);
        var snesDirName = context.GetSystems().Single(s => s.GameSystemType == GameSystemType.SuperNintendo)
            .GetDirName(DirStructureStyle.Retroachievements);

        var outputSnesDir = Path.Combine(_outputDir, snesDirName);
        Directory.CreateDirectory(outputSnesDir);
        var outFile = Path.Combine(outputSnesDir, "dup.sfc");
        await File.WriteAllTextAsync(outFile, "moved-content", TestContext.Current.CancellationToken);

        var inputSnesDir = Path.Combine(_inputDir, snesDirName);
        Directory.CreateDirectory(inputSnesDir);
        var existingInFile = Path.Combine(inputSnesDir, "dup.sfc");
        await File.WriteAllTextAsync(existingInFile, "existing-content", TestContext.Current.CancellationToken);

        var generator = CreateGenerator(context);
        var progress = new RecordingProgress();

        var result = await generator.GenerateSet(progress, TestContext.Current.CancellationToken);

        Assert.Equal(1, result.RemovedRoms);
        Assert.False(File.Exists(outFile));
        Assert.Equal("existing-content",
            await File.ReadAllTextAsync(existingInFile, TestContext.Current.CancellationToken));

        var uniqueMovedFile = Path.Combine(inputSnesDir, "dup.sfc (0)");
        Assert.True(File.Exists(uniqueMovedFile));
        Assert.Equal("moved-content",
            await File.ReadAllTextAsync(uniqueMovedFile, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GenerateSet_WithEmptyInputDir_ReportsFiniteProgressWithoutNaNOrInfinity()
    {
        var context = CreateContext(DirStructureStyle.Retroachievements, checkAll: false);
        AddRom(context, GameSystemType.GameBoyAdvance, "Test Game", Md5Hex("dummy"));

        var generator = CreateGenerator(context);
        var progress = new RecordingProgress();

        var result = await generator.GenerateSet(progress, TestContext.Current.CancellationToken);

        Assert.Equal(0, result.AddedRoms);
        Assert.NotEmpty(progress.Reports);
        Assert.All(progress.Reports, report =>
        {
            Assert.False(double.IsNaN(report.systemProgress), "systemProgress was NaN");
            Assert.False(double.IsInfinity(report.systemProgress), "systemProgress was Infinity");
            Assert.False(double.IsNaN(report.totalProgress), "totalProgress was NaN");
            Assert.False(double.IsInfinity(report.totalProgress), "totalProgress was Infinity");
        });
        Assert.Equal(100, progress.Reports[^1].totalProgress);
        Assert.Equal(100, progress.Reports[^1].systemProgress);
    }

    [Fact]
    public async Task GenerateSet_WithNoCheckedSystems_ReportsFiniteProgressWithoutNaNOrInfinity()
    {
        var context = CreateContext(DirStructureStyle.Retroachievements, checkAll: false);
        var generator = CreateGenerator(context);
        var progress = new RecordingProgress();

        var result = await generator.GenerateSet(progress, TestContext.Current.CancellationToken);

        Assert.Equal(0, result.AddedRoms);
        Assert.NotEmpty(progress.Reports);
        Assert.All(progress.Reports, report =>
        {
            Assert.False(double.IsNaN(report.systemProgress), "systemProgress was NaN");
            Assert.False(double.IsInfinity(report.systemProgress), "systemProgress was Infinity");
            Assert.False(double.IsNaN(report.totalProgress), "totalProgress was NaN");
            Assert.False(double.IsInfinity(report.totalProgress), "totalProgress was Infinity");
        });
        Assert.Equal(100, progress.Reports[^1].totalProgress);
        Assert.Equal(100, progress.Reports[^1].systemProgress);
    }

    [Fact]
    public async Task GenerateSet_ComputeCrc32_UppercaseZipExtensionUsesEntryCrcAndNoLeadingSlash()
    {
        var context = CreateContext(DirStructureStyle.Retroachievements, checkAll: false);
        var rom = AddRom(context, GameSystemType.Arcade, "upper", Md5Hex("upper"));

        var payload = "hello uppercase zip rom payload"u8.ToArray();
        var expectedEntryCrc = Crc32.HashToUInt32(payload);

        var zipPath = Path.Combine(_inputDir, "upper.ZIP");
        CreateZipWithEntry(zipPath, "rom.bin", payload);
        var containerCrc = Crc32.HashToUInt32(await File.ReadAllBytesAsync(zipPath, TestContext.Current.CancellationToken));
        Assert.NotEqual(expectedEntryCrc, containerCrc);

        var generator = CreateGenerator(context);
        var progress = new RecordingProgress();

        var result = await generator.GenerateSet(progress, TestContext.Current.CancellationToken);

        Assert.Equal(1, result.AddedRoms);
        Assert.Empty(progress.Reports[^1].exceptions);
        var added = Assert.Single(rom.RomFiles);
        Assert.Equal("upper.ZIP", added.FilePath);
        Assert.False(added.FilePath.StartsWith('/'));
        Assert.Equal(expectedEntryCrc, added.Crc32);
        Assert.True(RomStorageService.Default.Exists(added));
    }

    [Fact]
    public async Task GenerateSet_ComputeCrc32_EmptyZipThrowsInvalidDataAndLeavesRomFilesEmpty()
    {
        var context = CreateContext(DirStructureStyle.Retroachievements, checkAll: false);
        var rom = AddRom(context, GameSystemType.Arcade, "empty", Md5Hex("empty"));

        var emptyZipPath = Path.Combine(_inputDir, "empty.zip");
        using (var archive = ZipFile.Open(emptyZipPath, ZipArchiveMode.Create))
        {
            // Intentionally leave archive empty.
        }

        var generator = CreateGenerator(context);
        var progress = new RecordingProgress();

        var result = await generator.GenerateSet(progress, TestContext.Current.CancellationToken);

        Assert.Equal(0, result.AddedRoms);
        Assert.Empty(rom.RomFiles);
        Assert.True(File.Exists(emptyZipPath));
        var error = Assert.Single(progress.Reports[^1].exceptions);
        Assert.Contains("contains no entries", error);
    }

    [Fact]
    public async Task GenerateSet_MultiFilePs1Rom_MovesAllFilesIntoSubdirAndTracksAllPaths()
    {
        var context = CreateContext(DirStructureStyle.Retroachievements, checkAll: false);
        var ps1DirName = context.GetSystems().Single(s => s.GameSystemType == GameSystemType.PlayStation)
            .GetDirName(DirStructureStyle.Retroachievements);

        var sourceSubdir = Path.Combine(_inputDir, "MultiDiscGame");
        Directory.CreateDirectory(sourceSubdir);

        var (cuePath, track1Path, track2Path, expectedHash) = CreateMinimalPs1Image(sourceSubdir, "MultiDiscGame");
        var ps1Rom = AddRom(context, GameSystemType.PlayStation, "MultiDiscGame", expectedHash);

        var generator = CreateGenerator(context);
        var progress = new RecordingProgress();

        var result = await generator.GenerateSet(progress, TestContext.Current.CancellationToken);

        Assert.Empty(progress.Reports[^1].exceptions);
        Assert.Equal(1, result.AddedRoms);
        Assert.Equal(3, ps1Rom.RomFiles.Count);

        Assert.False(File.Exists(cuePath));
        Assert.False(File.Exists(track1Path));
        Assert.False(File.Exists(track2Path));
        Assert.False(Directory.Exists(sourceSubdir));

        var expectedPaths = new[]
        {
            Path.Combine("MultiDiscGame", "MultiDiscGame.cue"),
            Path.Combine("MultiDiscGame", "track1.bin"),
            Path.Combine("MultiDiscGame", "track2.bin")
        };

        foreach (var relPath in expectedPaths)
        {
            Assert.Contains(ps1Rom.RomFiles, rf => rf.FilePath == relPath && RomStorageService.Default.Exists(rf));
            Assert.True(File.Exists(Path.Combine(_outputDir, ps1DirName, relPath)));
        }
    }

    [Fact]
    public async Task GenerateFromPatch_WhenPatchFails_LeavesTargetRomFilesUnmodifiedAndCleansUp()
    {
        var context = CreateContext(DirStructureStyle.Retroachievements, checkAll: false);
        var targetRom = AddRom(context, GameSystemType.SuperNintendo, "Patched Game", Md5Hex("target"),
            "Patched Game.sfc");
        var snesDirName = context.GetSystems().Single(s => s.GameSystemType == GameSystemType.SuperNintendo)
            .GetDirName(DirStructureStyle.Retroachievements);

        var srcPath = Path.Combine(_tempDir, "source.sfc");
        await File.WriteAllBytesAsync(srcPath, [1, 2, 3, 4], TestContext.Current.CancellationToken);
        var srcRomFile = new RomFile { FilePath = srcPath };

        var badPatchPath = Path.Combine(_tempDir, "invalid.bps");
        await File.WriteAllBytesAsync(badPatchPath, "NOT_A_BPS_PATCH"u8.ToArray(),
            TestContext.Current.CancellationToken);

        await Assert.ThrowsAnyAsync<Exception>(() =>
            RomSetGenerator.GenerateFromPatch(srcRomFile, targetRom, badPatchPath));

        Assert.Empty(targetRom.RomFiles);
        Assert.False(File.Exists(Path.Combine(_outputDir, snesDirName, "Patched Game.sfc")));
    }

    [Fact]
    public async Task GenerateFromPatchAsync_WhenPatchFails_LeavesTargetRomFilesUnmodifiedAndCleansUp()
    {
        var context = CreateContext(DirStructureStyle.Retroachievements, checkAll: false);
        var targetRom = AddRom(context, GameSystemType.SuperNintendo, "Patched Game", Md5Hex("target"),
            "Patched Game.sfc");
        var snesDirName = context.GetSystems().Single(s => s.GameSystemType == GameSystemType.SuperNintendo)
            .GetDirName(DirStructureStyle.Retroachievements);

        var srcPath = Path.Combine(_tempDir, "source.sfc");
        await File.WriteAllBytesAsync(srcPath, [1, 2, 3, 4], TestContext.Current.CancellationToken);
        var srcRomFile = new RomFile { FilePath = srcPath };

        var badPatchPath = Path.Combine(_tempDir, "invalid.bps");
        await File.WriteAllBytesAsync(badPatchPath, "NOT_A_BPS_PATCH"u8.ToArray(),
            TestContext.Current.CancellationToken);

        var generator = CreateGenerator(context);
        await Assert.ThrowsAnyAsync<Exception>(() =>
            generator.GenerateFromPatchAsync(srcRomFile, targetRom, badPatchPath));

        Assert.Empty(targetRom.RomFiles);
        Assert.False(File.Exists(Path.Combine(_outputDir, snesDirName, "Patched Game.sfc")));
    }

    private static void CreateZipWithEntry(string zipPath, string entryName, byte[] payload)
    {
        using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        var entry = archive.CreateEntry(entryName);
        using var stream = entry.Open();
        stream.Write(payload);
    }

    private static (string CuePath, string Track1Path, string Track2Path, string ExpectedHash) CreateMinimalPs1Image(
        string directory, string baseName)
    {
        const int sectorSize = 2352;
        const int headerSize = 24;
        const int userDataSize = 2048;
        const uint pvdSector = 16;
        const uint rootDirSector = 18;
        const uint systemCnfSector = 19;
        const uint exeSector = 20;
        const int totalSectors = 22;

        var systemCnfBytes = Encoding.ASCII.GetBytes("BOOT = cdrom:\\GAME.EXE;1\n");

        var exeBytes = new byte[userDataSize];
        Encoding.ASCII.GetBytes("PS-X EXE").CopyTo(exeBytes, 0);
        BitConverter.GetBytes(0).CopyTo(exeBytes, 28); // FileSize = 0 -> hashes first 2048 bytes

        var track1 = new byte[totalSectors * sectorSize];

        void WriteSectorData(uint sector, byte[] data)
        {
            Array.Copy(data, 0, track1, (int)(sector * sectorSize + headerSize), data.Length);
        }

        // Set sector 16 MSF header to 00:02:16 (BCD) so FileSectorOffset == 0
        var pvdHeaderOffset = (int)(pvdSector * sectorSize);
        track1[pvdHeaderOffset + 12] = 0x00;
        track1[pvdHeaderOffset + 13] = 0x02;
        track1[pvdHeaderOffset + 14] = 0x16;

        // Primary Volume Descriptor at sector 16
        var pvd = new byte[userDataSize];
        pvd[0] = 0x01; // Primary Volume Descriptor
        Encoding.ASCII.GetBytes("CD001").CopyTo(pvd, 1);
        pvd[6] = 0x01;
        WriteDirectoryRecord(pvd.AsSpan(156, 34), rootDirSector, userDataSize, "\0");
        WriteSectorData(pvdSector, pvd);

        // Root directory at sector 18
        var rootDir = new byte[userDataSize];
        var offset = 0;
        offset += WriteDirectoryRecord(rootDir.AsSpan(offset), systemCnfSector, systemCnfBytes.Length, "SYSTEM.CNF;1");
        WriteDirectoryRecord(rootDir.AsSpan(offset), exeSector, exeBytes.Length, "GAME.EXE;1");
        WriteSectorData(rootDirSector, rootDir);

        WriteSectorData(systemCnfSector, systemCnfBytes);
        WriteSectorData(exeSector, exeBytes);

        var track1Path = Path.Combine(directory, "track1.bin");
        var track2Path = Path.Combine(directory, "track2.bin");
        var cuePath = Path.Combine(directory, $"{baseName}.cue");

        File.WriteAllBytes(track1Path, track1);
        File.WriteAllBytes(track2Path, new byte[sectorSize]);

        var cueContent =
            "FILE \"track1.bin\" BINARY\n" +
            "  TRACK 01 MODE2/2352\n" +
            "    INDEX 01 00:00:00\n" +
            "FILE \"track2.bin\" BINARY\n" +
            "  TRACK 02 AUDIO\n" +
            "    INDEX 01 00:00:00\n";
        File.WriteAllText(cuePath, cueContent);

        using var hasher = MD5.Create();
        var nameBytes = Encoding.ASCII.GetBytes("GAME.EXE");
        hasher.TransformBlock(nameBytes, 0, nameBytes.Length, null, 0);
        hasher.TransformFinalBlock(exeBytes, 0, userDataSize);
        var expectedHash = Convert.ToHexStringLower(hasher.Hash!);

        return (cuePath, track1Path, track2Path, expectedHash);
    }

    private static int WriteDirectoryRecord(Span<byte> dest, uint lba, int length, string identifier)
    {
        var idBytes = Encoding.ASCII.GetBytes(identifier);
        var recordLen = 33 + idBytes.Length;
        if (recordLen % 2 != 0) recordLen++;

        dest[0] = (byte)recordLen;
        WriteInt32LsbMsb(dest.Slice(2, 8), (int)lba);
        WriteInt32LsbMsb(dest.Slice(10, 8), length);
        WriteInt16LsbMsb(dest.Slice(28, 4), 1);
        dest[32] = (byte)idBytes.Length;
        idBytes.CopyTo(dest[33..]);

        return recordLen;
    }

    private static void WriteInt32LsbMsb(Span<byte> dest, int value)
    {
        BitConverter.GetBytes(value).CopyTo(dest[..4]);
        dest[4] = (byte)(value >> 24);
        dest[5] = (byte)(value >> 16);
        dest[6] = (byte)(value >> 8);
        dest[7] = (byte)value;
    }

    private static void WriteInt16LsbMsb(Span<byte> dest, short value)
    {
        BitConverter.GetBytes(value).CopyTo(dest[..2]);
        dest[2] = (byte)(value >> 8);
        dest[3] = (byte)value;
    }

    private sealed class RecordingProgress : IProgress<RomSetGeneratorProgress>
    {
        public List<ProgressSnapshot> Reports { get; } = [];

        public void Report(RomSetGeneratorProgress value)
        {
            Reports.Add(new ProgressSnapshot(
                value.systemProgress,
                value.totalProgress,
                value.currentSystem,
                [.. value.exceptions]));
        }
    }

    private sealed record ProgressSnapshot(
        double systemProgress,
        double totalProgress,
        string currentSystem,
        List<string> exceptions);
}