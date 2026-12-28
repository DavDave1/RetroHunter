using System.Buffers.Binary;
using System.IO.Compression;
using RetroHunter.Models;
using RetroHunter.Services;

namespace RetroHunter.Tests.ViewModelsTests;

public class WorkflowServicesTests : IDisposable
{
    private readonly string _tempDir;

    public WorkflowServicesTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"RetroHunterWorkflowTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    private string CreatePatchZip(params (string EntryName, uint SourceCrc)[] patches)
    {
        var zipPath = Path.Combine(_tempDir, $"patches_{Guid.NewGuid():N}.zip");
        using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach (var (entryName, sourceCrc) in patches)
        {
            var entry = archive.CreateEntry(entryName);
            using var stream = entry.Open();
            if (entryName.EndsWith(".bps", StringComparison.OrdinalIgnoreCase))
            {
                // Minimal valid BPS header: "BPS1" + varint(0) x3 + sourceCRC + targetCRC + patchCRC
                var bytes = new byte[4 + 3 + 12];
                "BPS1"u8.CopyTo(bytes);
                bytes[4] = 0x80;
                bytes[5] = 0x80;
                bytes[6] = 0x80;
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(7, 4), sourceCrc);
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(11, 4), 0u);
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(15, 4), 0u);
                stream.Write(bytes);
            }
            else
            {
                stream.Write("not a bps"u8);
            }
        }
        return zipPath;
    }

    private static Rom CreateRomInSystem(uint? existingSourceCrc = null)
    {
        var system = new GameSystem(GameSystemData.GameSystemType.SuperNintendo);
        var sourceRom = new Rom { Hash = "src", RaName = "Source (USA)" };
        if (existingSourceCrc.HasValue)
            sourceRom.RomFiles.Add(new RomFile { FilePath = "source.sfc", Crc32 = existingSourceCrc.Value });

        var targetRom = new Rom { Hash = "tgt", RaName = "Hacked (USA)", PatchUrl = "https://example.com/patch.zip" };
        var game = new Game { Name = "Hacked", Roms = [sourceRom, targetRom] };
        system.Games.Add(game);
        game.InitParents(new Ra2DatModel(), system);
        return targetRom;
    }

    [Fact]
    public async Task RomCompressionWorkflow_Success_CompressesSavesReportsProgressAndShowsRatio()
    {
        var compressService = new FakeCompressService { ProgressSteps = [30f, 100f] };
        var factory = new FakeCompressServiceFactory(compressService);
        var dbContext = new FakeDbContext();
        var dialogs = new FakeDialogService();
        var callCount = 0;
        var storage = new FakeRomStorageService
        {
            SizeResolver = _ => ++callCount == 1 ? 1000 : 500
        };
        var rom = new Rom { Hash = "r1", RaName = "Game (USA)" };
        var updates = new List<TaskProgressUpdate>();
        var progress = new SyncProgress<TaskProgressUpdate>(updates.Add);

        var workflow = new RomCompressionWorkflow(factory, dbContext, new FakeSettingsManager(), storage, dialogs);

        var result = await workflow.CompressRomAsync(rom, progress);

        Assert.True(result);
        Assert.Equal(1, factory.CreateCallCount);
        Assert.Equal(1, compressService.CompressCallCount);
        Assert.Equal(1, dbContext.SaveChangesCallCount);
        Assert.Single(dialogs.Infos);
        Assert.Contains("50.0", dialogs.Infos[0].Message);
        Assert.Contains(updates, u => u.Value == 30);
        Assert.Contains(updates, u => u.Value == 100);
    }

    [Fact]
    public async Task RomCompressionWorkflow_Failure_ShowsErrorAndReturnsFalse()
    {
        var compressService = new FakeCompressService { ExceptionToThrow = new InvalidOperationException("tool crashed") };
        var dbContext = new FakeDbContext();
        var dialogs = new FakeDialogService();
        var rom = new Rom { Hash = "r1", RaName = "Game (USA)" };
        var workflow = new RomCompressionWorkflow(
            new FakeCompressServiceFactory(compressService), dbContext, new FakeSettingsManager(),
            new FakeRomStorageService(), dialogs);

        var result = await workflow.CompressRomAsync(rom);

        Assert.False(result);
        Assert.Equal(0, dbContext.SaveChangesCallCount);
        Assert.Single(dialogs.Errors);
        Assert.Contains("tool crashed", dialogs.Errors[0].Message);
    }

    [Fact]
    public async Task PatchService_NoBpsInArchive_ShowsErrorAndReturnsFalse()
    {
        var zipPath = CreatePatchZip(("readme.txt", 0));
        var raClient = new FakeRaClient { DownloadPatchResult = zipPath };
        var dialogs = new FakeDialogService();
        var generator = new FakeRomSetGenerator();
        var service = new PatchService(
            raClient, new FakeDbContext(), new FakeRomStorageService(), generator, dialogs, new FakeFilePickerService());

        var result = await service.ApplyPatchAsync(CreateRomInSystem());

        Assert.False(result);
        Assert.Single(dialogs.Errors);
        Assert.Equal("Failed to find patch file", dialogs.Errors[0].Title);
        Assert.Empty(generator.PatchCalls);
    }

    [Fact]
    public async Task PatchService_MultiplePatchesCanceled_ReturnsFalse()
    {
        var zipPath = CreatePatchZip(("a.bps", 0x1234), ("b.bps", 0x5678));
        var raClient = new FakeRaClient { DownloadPatchResult = zipPath };
        var dialogs = new FakeDialogService { PatchSelectResult = null };
        var generator = new FakeRomSetGenerator();
        var service = new PatchService(
            raClient, new FakeDbContext(), new FakeRomStorageService(), generator, dialogs, new FakeFilePickerService());

        var result = await service.ApplyPatchAsync(CreateRomInSystem(0x1234));

        Assert.False(result);
        Assert.Equal(1, dialogs.ShowPatchSelectCallCount);
        Assert.Equal(2, dialogs.LastOfferedPatches?.Count);
        Assert.Empty(generator.PatchCalls);
    }

    [Fact]
    public async Task PatchService_MatchingSourceRomInSystem_AppliesPatchSavesAndShowsInfo()
    {
        const uint sourceCrc = 0xDEADBEEF;
        var zipPath = CreatePatchZip(("Hacked (USA).bps", sourceCrc));
        var raClient = new FakeRaClient { DownloadPatchResult = zipPath };
        var dbContext = new FakeDbContext();
        var dialogs = new FakeDialogService();
        var generator = new FakeRomSetGenerator();
        var rom = CreateRomInSystem(sourceCrc);
        var updates = new List<TaskProgressUpdate>();
        var service = new PatchService(
            raClient, dbContext, new FakeRomStorageService(), generator, dialogs, new FakeFilePickerService());

        var result = await service.ApplyPatchAsync(rom, new SyncProgress<TaskProgressUpdate>(updates.Add));

        Assert.True(result);
        Assert.Single(generator.PatchCalls);
        Assert.Same(rom, generator.PatchCalls[0].Target);
        Assert.Equal(1, dbContext.SaveChangesCallCount);
        Assert.Single(dialogs.Infos);
        Assert.Equal("Patch applied", dialogs.Infos[0].Title);
        Assert.Contains(updates, u => u.Message == "Downloading patch file...");
        Assert.Contains(updates, u => u.Message == "Applying patch...");
    }

    [Fact]
    public async Task PatchService_MissingSourceRomAndPickerCanceled_ReturnsFalse()
    {
        var zipPath = CreatePatchZip(("Hacked (USA).bps", 0xCAFEBABE));
        var raClient = new FakeRaClient { DownloadPatchResult = zipPath };
        var dbContext = new FakeDbContext();
        var dialogs = new FakeDialogService();
        var picker = new FakeFilePickerService();
        var generator = new FakeRomSetGenerator();
        var service = new PatchService(
            raClient, dbContext, new FakeRomStorageService(), generator, dialogs, picker);

        var result = await service.ApplyPatchAsync(CreateRomInSystem(existingSourceCrc: null));

        Assert.False(result);
        Assert.Single(picker.OpenFileCalls);
        Assert.Single(dialogs.Errors);
        Assert.Empty(generator.PatchCalls);
        Assert.Equal(0, dbContext.SaveChangesCallCount);
    }

    private sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
