using System;
using System.Threading.Tasks;
using RetroHunter.Models;
using RetroHunter.Persistence;

namespace RetroHunter.Services;

public sealed class RomCompressionWorkflow(
    ICompressServiceFactory compressServiceFactory,
    IDbContext dbContext,
    ISettingsManager settingsManager,
    IRomStorageService romStorageService,
    IDialogService dialogService) : IRomCompressionWorkflow
{
    public async Task<bool> CompressRomAsync(Rom rom, IProgress<TaskProgressUpdate>? progress = null)
    {
        progress?.Report(new TaskProgressUpdate(Message: $"Compressing {rom.RaName}", Value: 0, Indeterminate: false));

        try
        {
            var sizeBefore = romStorageService.GetSize(rom);
            var compressor = compressServiceFactory.CreateCompressService(settingsManager.Settings, rom);
            var compressProgress = progress != null ? new CompressProgressAdapter(progress) : null;

            await compressor.CompressRom(dbContext.UserConfig, rom, compressProgress);
            await dbContext.SaveChangesAsync();

            var ratio = sizeBefore > 0 ? 100 * romStorageService.GetSize(rom) / (float)sizeBefore : 0f;
            await dialogService.ShowInfoAsync("ROM compression completed",
                $"ROM {rom.RaName} compressed successfully.\nCompression ratio: {ratio:F1}");
            return true;
        }
        catch (Exception ex)
        {
            await dialogService.ShowErrorAsync($"Failed to compress {rom.RaName}", ex.Message);
            return false;
        }
    }

    private sealed class CompressProgressAdapter(IProgress<TaskProgressUpdate> target) : IProgress<CompressProgress>
    {
        public void Report(CompressProgress value)
        {
            target.Report(new TaskProgressUpdate(Value: (int)value.Percent));
        }
    }
}
