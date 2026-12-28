using System;
using System.Linq;
using System.Threading.Tasks;
using RetroHunter.Models;
using RetroHunter.Persistence;
using RetroHunter.Utils;
using RomPatcher;

namespace RetroHunter.Services;

public sealed class PatchService(
    IRaClient raClient,
    IDbContext dbContext,
    IRomStorageService romStorageService,
    IRomSetGenerator romSetGenerator,
    IDialogService dialogService,
    IFilePickerService filePickerService) : IPatchService
{
    public async Task<bool> ApplyPatchAsync(Rom rom, IProgress<TaskProgressUpdate>? progress = null)
    {
        try
        {
            progress?.Report(new TaskProgressUpdate(Message: "Downloading patch file...", Value: 0, Indeterminate: true));

            var patchArchiveFile = await raClient.DownloadPatch(rom.PatchUrl);

            using var patchArchive = new ExtractedPatchArchive(patchArchiveFile);
            await patchArchive.ExtractPatch();

            var patches = patchArchive.FindPatchByName(rom.RaName, "bps").ToList();
            if (patches.Count == 0)
                patches = patchArchive.FindPatchByExtension("bps").ToList();

            if (patches.Count == 0)
            {
                await dialogService.ShowErrorAsync("Failed to find patch file",
                    "Patch archive does not contain any supported patch file.\nSupported patch extensions are: .bps");
                return false;
            }

            string patchFile;
            if (patches.Count > 1)
            {
                var selectedPatch = await dialogService.ShowPatchSelectDialogAsync(patches);
                if (selectedPatch == null)
                    return false;

                patchFile = selectedPatch.FullName;
            }
            else
            {
                patchFile = patches[0].FullName;
            }

            var sourceCrc = await Patcher.GetSourceCrc32(patchFile);

            var sourceRomFile = rom.Game?.GameSystem?.Games
                .SelectMany(g => g.Roms)
                .SelectMany(r => r.RomFiles)
                .FirstOrDefault(rf => rf.Crc32 == sourceCrc);

            if (sourceRomFile == null)
            {
                await dialogService.ShowErrorAsync("Failed to find source ROM",
                    $"Failed to find source ROM for {rom.RaName}.\nPlease select manually");

                var gameSystem = rom.Game?.GameSystem
                    ?? throw new InvalidOperationException($"GameSystem is null for ROM '{rom.RaName}'.");

                var extensions = gameSystem.GameSystemType.Extensions().Select(e => $"*{e}");
                var opts = new FileOpenOptions(
                    Title: $"Select ROM file for {rom.RaName}",
                    AllowMultiple: false,
                    FileTypeFilters:
                    [
                        new FileTypeFilter(
                            Name: "Rom File",
                            Patterns: [.. extensions, "*.zip"],
                            AppleUniformTypeIdentifiers: ["zip"],
                            MimeTypes: ["application/*"])
                    ]);

                while (true)
                {
                    var selectedPath = await filePickerService.OpenFileAsync(opts);
                    if (string.IsNullOrEmpty(selectedPath))
                        return false;

                    // Create a temp RomFile object to open the related file stream.
                    // The actual database object will be created by RomSetGenerator.
                    var candidateRomFile = new RomFile
                    {
                        FilePath = selectedPath
                    };

                    using var romFileStream = romStorageService.OpenStream(candidateRomFile);
                    romFileStream.Open(RomFileStream.OpenMode.StreamCompressed);

                    var crc32 = await romFileStream.GetCrc32();
                    if (crc32 == sourceCrc)
                    {
                        sourceRomFile = candidateRomFile;
                        break;
                    }

                    await dialogService.ShowErrorAsync("Failed to find source ROM",
                        "Selected source rom is not valid, please select another file.");
                }
            }

            progress?.Report(new TaskProgressUpdate(Message: "Applying patch..."));
            await romSetGenerator.GenerateFromPatchAsync(sourceRomFile, rom, patchFile);
            await dbContext.SaveChangesAsync();

            await dialogService.ShowInfoAsync("Patch applied", $"Succesfully created {rom.RaName} from patch");
            return true;
        }
        catch (Exception e)
        {
            await dialogService.ShowErrorAsync("Failed to apply patch", e.Message);
            return false;
        }
    }
}
