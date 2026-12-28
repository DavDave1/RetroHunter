using System.Globalization;
using System.IO.Hashing;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using RetroHunter.Models;
using RetroHunter.Services;
using static RetroHunter.Models.GameSystemData;

namespace RetroHunter.Tests.ServicesTests;

public class CompressionServicesTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _fakeExePath;

    public CompressionServicesTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"RetroHunterCompressionTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _fakeExePath = Path.Combine(_tempDir, "fake-tool");
        File.WriteAllText(_fakeExePath, "stub");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    private (UserConfig Config, Rom Rom) CreateRom(GameSystemType systemType, string gameName, params string[] relPaths)
    {
        var config = new UserConfig
        {
            OutputRomsDirectory = _tempDir,
            DirStructureStyle = DirStructureStyle.Retroachievements
        };

        var root = new Ra2DatModel { UserConfig = config };
        var system = new GameSystem(systemType);
        var game = new Game { Name = gameName };
        var rom = new Rom { Hash = Guid.NewGuid().ToString("N"), RaName = gameName };

        game.Roms.Add(rom);
        system.Games.Add(game);
        root.Systems.Add(system);
        root.InitParents();

        foreach (var relPath in relPaths)
        {
            var rf = rom.AddRomFile(relPath, 0x12345678);
            var fullPath = RomPathResolver.GetAbsolutePath(rf);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            File.WriteAllBytes(fullPath, Encoding.UTF8.GetBytes($"original:{relPath}"));
        }

        return (config, rom);
    }

    private static uint ComputeExpectedCrc32(byte[] data) => Crc32.HashToUInt32(data);

    [Fact]
    public async Task Chdman_CompressRom_CD_ComputesCrc32_DeletesOriginalsByAbsolutePath_ReplacesRomFiles()
    {
        const string cueRelPath = "my.cue.dir/Game (USA).cue.v1.cue";
        const string binRelPath = "my.cue.dir/Game (USA).bin";
        var (config, rom) = CreateRom(GameSystemType.PlayStation, "Game (USA)", cueRelPath, binRelPath);

        var cueAbsPath = RomPathResolver.GetAbsolutePath(rom.RomFiles[0]);
        var binAbsPath = RomPathResolver.GetAbsolutePath(rom.RomFiles[1]);
        var expectedOutRelPath = Path.ChangeExtension(cueRelPath, ".chd");
        var expectedOutAbsPath = Path.ChangeExtension(cueAbsPath, ".chd");

        // Place a decoy file at the buggy path (without system subdir) and verify it is NOT deleted.
        var decoyPath = Path.Combine(config.OutputRomsDirectory, cueRelPath);
        Directory.CreateDirectory(Path.GetDirectoryName(decoyPath)!);
        File.WriteAllText(decoyPath, "decoy");

        var fakeOutputBytes = Encoding.UTF8.GetBytes("fake-chd-binary-payload");
        var runner = new FakeProcessRunner((fileName, args, _, onStderr) =>
        {
            Assert.Equal(_fakeExePath, fileName);
            Assert.Equal(["createcd", "-i", cueAbsPath, "-o", expectedOutAbsPath, "-f"], args);
            onStderr?.Invoke("Compressing, 50.5% complete...");
            File.WriteAllBytes(expectedOutAbsPath, fakeOutputBytes);
            onStderr?.Invoke("Compression complete ... final ratio = 42.0%");
            return 0;
        });

        var chdman = new Chdman(NullLogger.Instance, _fakeExePath, runner);
        var reports = new List<float>();
        var progress = new SyncProgress<CompressProgress>(p => reports.Add(p.Percent));

        await chdman.CompressRom(config, rom, progress);

        Assert.True(File.Exists(expectedOutAbsPath));
        Assert.False(File.Exists(cueAbsPath));
        Assert.False(File.Exists(binAbsPath));
        Assert.True(File.Exists(decoyPath));

        var onlyFile = Assert.Single(rom.RomFiles);
        Assert.Equal(expectedOutRelPath, onlyFile.FilePath);
        Assert.Equal(expectedOutAbsPath, RomPathResolver.GetAbsolutePath(onlyFile));
        Assert.Equal(ComputeExpectedCrc32(fakeOutputBytes), onlyFile.Crc32);
        Assert.Equal([50.5f, 100f], reports);
    }

    [Fact]
    public async Task Chdman_CompressRom_DVD_UsesCreateDvdAndReplacesRomFiles()
    {
        const string isoRelPath = "Disc (USA).iso";
        var (config, rom) = CreateRom(GameSystemType.PlayStation2, "Disc (USA)", isoRelPath);

        var isoAbsPath = RomPathResolver.GetAbsolutePath(rom.RomFiles[0]);
        var expectedOutAbsPath = Path.ChangeExtension(isoAbsPath, ".chd");
        var fakeOutputBytes = Encoding.UTF8.GetBytes("fake-dvd-chd");

        var runner = new FakeProcessRunner((_, args, _, _) =>
        {
            Assert.Equal(["createdvd", "-i", isoAbsPath, "-o", expectedOutAbsPath, "-f"], args);
            File.WriteAllBytes(expectedOutAbsPath, fakeOutputBytes);
            return 0;
        });

        var chdman = new Chdman(null, _fakeExePath, runner);
        await chdman.CompressRom(config, rom);

        Assert.False(File.Exists(isoAbsPath));
        Assert.True(File.Exists(expectedOutAbsPath));

        var onlyFile = Assert.Single(rom.RomFiles);
        Assert.Equal("Disc (USA).chd", onlyFile.FilePath);
        Assert.Equal(ComputeExpectedCrc32(fakeOutputBytes), onlyFile.Crc32);
    }

    [Fact]
    public async Task Chdman_CompressRom_ProcessFailure_ThrowsAndPreservesOriginals()
    {
        const string cueRelPath = "Fail.cue";
        const string binRelPath = "Fail.bin";
        var (config, rom) = CreateRom(GameSystemType.PlayStation, "Fail", cueRelPath, binRelPath);

        var cueAbsPath = RomPathResolver.GetAbsolutePath(rom.RomFiles[0]);
        var binAbsPath = RomPathResolver.GetAbsolutePath(rom.RomFiles[1]);
        var reports = new List<float>();

        var runner = new FakeProcessRunner((_, _, _, onStderr) =>
        {
            onStderr?.Invoke("Compressing, 25.0% complete...");
            return 1;
        });

        var chdman = new Chdman(NullLogger.Instance, _fakeExePath, runner);
        var ex = await Assert.ThrowsAsync<Exception>(() =>
            chdman.CompressRom(config, rom, new SyncProgress<CompressProgress>(p => reports.Add(p.Percent))));

        Assert.Contains("1", ex.Message);
        Assert.True(File.Exists(cueAbsPath));
        Assert.True(File.Exists(binAbsPath));
        Assert.Equal(2, rom.RomFiles.Count);
        Assert.Equal([25.0f], reports);
    }

    [Fact]
    public async Task Chdman_CompressRom_MissingOutputFile_ThrowsAndPreservesOriginals()
    {
        var (config, rom) = CreateRom(GameSystemType.PlayStation, "MissingOut", "MissingOut.cue", "MissingOut.bin");
        var cueAbsPath = RomPathResolver.GetAbsolutePath(rom.RomFiles[0]);
        var binAbsPath = RomPathResolver.GetAbsolutePath(rom.RomFiles[1]);

        var runner = new FakeProcessRunner((_, _, _, _) => 0);
        var chdman = new Chdman(NullLogger.Instance, _fakeExePath, runner);

        await Assert.ThrowsAsync<FileNotFoundException>(() => chdman.CompressRom(config, rom));

        Assert.True(File.Exists(cueAbsPath));
        Assert.True(File.Exists(binAbsPath));
        Assert.Equal(2, rom.RomFiles.Count);
    }

    [Theory]
    [InlineData(null, false, 0f)]
    [InlineData("", false, 0f)]
    [InlineData("Compressing,", false, 0f)]
    [InlineData("Compressing, ", false, 0f)]
    [InlineData("Compressing, abc% complete...", false, 0f)]
    [InlineData("Compressing, NaN% complete...", false, 0f)]
    [InlineData("chdman - MAME Compressed Hunks of Data", false, 0f)]
    [InlineData("Compressing, 5%", true, 5f)]
    [InlineData("Compressing, 12.3% complete... (ratio=61.3%)", true, 12.3f)]
    [InlineData("Compressing, 100.0% complete...", true, 100f)]
    [InlineData("Compressing, 42", true, 42f)]
    [InlineData("Compression complete ... final ratio = 58.2%", true, 100f)]
    public void Chdman_TryParseProgress_HandlesEdgeCases(string? line, bool expectedResult, float expectedPercent)
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            // Verify decimal parsing is culture-invariant even under comma-decimal locales.
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");

            var parsed = Chdman.TryParseProgress(line, out var percent);

            Assert.Equal(expectedResult, parsed);
            Assert.Equal(expectedPercent, percent);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    public async Task DolphinTool_CompressRom_ComputesCrc32_UsesChangeExtension_ReplacesRomFiles()
    {
        const string isoRelPath = "my.iso.dir/Game (USA).iso.v1.iso";
        var (config, rom) = CreateRom(GameSystemType.GameCube, "Game (USA)", isoRelPath);

        var isoAbsPath = RomPathResolver.GetAbsolutePath(rom.RomFiles[0]);
        var expectedOutRelPath = Path.ChangeExtension(isoRelPath, ".rvz");
        var expectedOutAbsPath = Path.ChangeExtension(isoAbsPath, ".rvz");

        // Place a decoy file at the buggy path (without system subdir) and verify it is NOT deleted.
        var decoyPath = Path.Combine(config.OutputRomsDirectory, isoRelPath);
        Directory.CreateDirectory(Path.GetDirectoryName(decoyPath)!);
        File.WriteAllText(decoyPath, "decoy");

        var fakeOutputBytes = Encoding.UTF8.GetBytes("fake-rvz-binary-payload");
        var runner = new FakeProcessRunner((fileName, args, _, _) =>
        {
            Assert.Equal(_fakeExePath, fileName);
            Assert.Equal(
                ["convert", "-i", isoAbsPath, "-o", expectedOutAbsPath, "-f", "rvz", "-c", "zstd", "-l", "19", "-b", "131072"],
                args);
            File.WriteAllBytes(expectedOutAbsPath, fakeOutputBytes);
            return 0;
        });

        var dolphinTool = new DolphinTool(NullLogger<DolphinTool>.Instance, _fakeExePath, runner);
        var reports = new List<float>();
        var progress = new SyncProgress<CompressProgress>(p => reports.Add(p.Percent));

        await dolphinTool.CompressRom(config, rom, progress);

        Assert.True(File.Exists(expectedOutAbsPath));
        Assert.False(File.Exists(isoAbsPath));
        Assert.True(File.Exists(decoyPath));

        var onlyFile = Assert.Single(rom.RomFiles);
        Assert.Equal(expectedOutRelPath, onlyFile.FilePath);
        Assert.Equal(expectedOutAbsPath, RomPathResolver.GetAbsolutePath(onlyFile));
        Assert.Equal(ComputeExpectedCrc32(fakeOutputBytes), onlyFile.Crc32);
        Assert.Equal([0f, 100f], reports);
    }

    [Fact]
    public async Task DolphinTool_CompressRom_ProcessFailure_ThrowsWithoutReporting100OrDeletingOriginal()
    {
        var (config, rom) = CreateRom(GameSystemType.GameCube, "FailGC", "FailGC.iso");
        var isoAbsPath = RomPathResolver.GetAbsolutePath(rom.RomFiles[0]);
        var reports = new List<float>();

        var runner = new FakeProcessRunner((_, _, _, _) => 2);
        var dolphinTool = new DolphinTool(NullLogger<DolphinTool>.Instance, _fakeExePath, runner);

        var ex = await Assert.ThrowsAsync<Exception>(() =>
            dolphinTool.CompressRom(config, rom, new SyncProgress<CompressProgress>(p => reports.Add(p.Percent))));

        Assert.Contains("DolphinTool", ex.Message);
        Assert.Contains("2", ex.Message);
        Assert.True(File.Exists(isoAbsPath));
        Assert.Single(rom.RomFiles);
        Assert.Equal([0f], reports);
    }

    [Fact]
    public async Task DolphinTool_CompressRom_MissingOutputFile_ThrowsAndPreservesOriginal()
    {
        var (config, rom) = CreateRom(GameSystemType.Wii, "MissingRvz", "MissingRvz.iso");
        var isoAbsPath = RomPathResolver.GetAbsolutePath(rom.RomFiles[0]);

        var runner = new FakeProcessRunner((_, _, _, _) => 0);
        var dolphinTool = new DolphinTool(NullLogger<DolphinTool>.Instance, _fakeExePath, runner);

        await Assert.ThrowsAsync<FileNotFoundException>(() => dolphinTool.CompressRom(config, rom));

        Assert.True(File.Exists(isoAbsPath));
        Assert.Single(rom.RomFiles);
    }

    [Fact]
    public async Task DolphinTool_CompressRom_SameOutputPath_DoesNotDeleteOutput()
    {
        var (config, rom) = CreateRom(GameSystemType.GameCube, "AlreadyRvz", "AlreadyRvz.rvz");
        var rvzAbsPath = RomPathResolver.GetAbsolutePath(rom.RomFiles[0]);
        var updatedBytes = Encoding.UTF8.GetBytes("recompressed-rvz");

        var runner = new FakeProcessRunner((_, _, _, _) =>
        {
            File.WriteAllBytes(rvzAbsPath, updatedBytes);
            return 0;
        });

        var dolphinTool = new DolphinTool(NullLogger<DolphinTool>.Instance, _fakeExePath, runner);
        await dolphinTool.CompressRom(config, rom);

        Assert.True(File.Exists(rvzAbsPath));
        var onlyFile = Assert.Single(rom.RomFiles);
        Assert.Equal("AlreadyRvz.rvz", onlyFile.FilePath);
        Assert.Equal(ComputeExpectedCrc32(updatedBytes), onlyFile.Crc32);
    }

    [Fact]
    public void Constructors_KeepLegacySignaturesWithoutProcessRunner()
    {
        _ = new Chdman(NullLogger.Instance, _fakeExePath);
        _ = new Chdman(null, _fakeExePath);
        _ = new DolphinTool(NullLogger<DolphinTool>.Instance, _fakeExePath);
    }

    private sealed class FakeProcessRunner(
        Func<string, IReadOnlyList<string>, Action<string>?, Action<string>?, int> handler) : IProcessRunner
    {
        public Task<int> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            Action<string>? onStandardOutput = null,
            Action<string>? onStandardError = null)
        {
            return Task.FromResult(handler(fileName, arguments, onStandardOutput, onStandardError));
        }
    }

    private sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}