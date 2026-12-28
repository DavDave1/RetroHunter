using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RetroHunter.Models;
using RetroHunter.Persistence;
using RetroHunter.Utils;
using RetroHunter.Utils.Matchers;
using RomPatcher;

namespace RetroHunter.Services;

public class RomSetGeneratorProgress
{
    public string currentFile = "";
    public string currentSystem = "";
    public List<string> exceptions = [];
    public double systemProgress;
    public double totalProgress;
}

public class RomSetGeneratorResult
{
    public int AddedRoms;
    public int RemovedRoms;
}

public interface IRomSetGenerator
{
    Task<RomSetGeneratorResult> GenerateSet(IProgress<RomSetGeneratorProgress> progress,
        CancellationToken cancellationToken);

    Task GenerateFromPatchAsync(RomFile srcRomFile, Rom targetRom, string patchFile);
}

public class RomSetGenerator(
    IDbContext context,
    MatcherFactory matcherFactory,
    ISettingsManager settingsManager,
    IRomStorageService? romStorageService = null) : IRomSetGenerator
{
    private readonly IRomStorageService _romStorageService = romStorageService ?? RomStorageService.Default;

    public async Task<RomSetGeneratorResult> GenerateSet(IProgress<RomSetGeneratorProgress> progress,
        CancellationToken cancellationToken)
    {
        RomSetGeneratorResult result = new();

        await Task.Run(() => { result.RemovedRoms = PrepareDirs(progress); }, cancellationToken);

        await Task.Run(async () => { result.AddedRoms = await MatchToRom(progress, cancellationToken); },
            cancellationToken);

        return result;
    }

    public Task GenerateFromPatchAsync(RomFile srcRomFile, Rom targetRom, string patchFile)
    {
        return GenerateFromPatch(srcRomFile, targetRom, patchFile, _romStorageService);
    }

    public static async Task GenerateFromPatch(RomFile srcRomFile, Rom targetRom, string patchFile,
        IRomStorageService? romStorageService = null)
    {
        var storage = romStorageService ?? RomStorageService.Default;
        using var romFileStream = storage.OpenStream(srcRomFile);
        romFileStream.Open(RomFileStream.OpenMode.ExtractToTempFile);

        using var srcStream = romFileStream.GetStream();

        var targetRomName = targetRom.RaName;
        var tempRomFile = new RomFile { FilePath = targetRomName.TrimStart('/') };
        tempRomFile.SetParent(targetRom);
        var targetRomPath = storage.GetAbsolutePath(tempRomFile);

        var targetDir = Path.GetDirectoryName(targetRomPath);
        if (!string.IsNullOrEmpty(targetDir)) Directory.CreateDirectory(targetDir);

        uint crc32;
        try
        {
            var patcher = new Patcher(patchFile, srcStream, targetRomPath);
            crc32 = await patcher.ApplyPatch();
        }
        catch
        {
            if (File.Exists(targetRomPath)) File.Delete(targetRomPath);
            throw;
        }

        if (storage.IsCompressed(srcRomFile))
        {
            tempRomFile.Crc32 = crc32;
            try
            {
                storage.Compress(tempRomFile);
            }
            catch
            {
                if (File.Exists(targetRomPath)) File.Delete(targetRomPath);
                var compressedPath = Path.ChangeExtension(targetRomPath, ".zip");
                if (File.Exists(compressedPath)) File.Delete(compressedPath);
                throw;
            }

            targetRom.AddRomFile(tempRomFile.FilePath, crc32);
        }
        else
        {
            targetRom.AddRomFile(targetRomName, crc32);
        }
    }

    private int PrepareDirs(IProgress<RomSetGeneratorProgress> progress)
    {
        RomSetGeneratorProgress progressInfo = new()
        {
            currentSystem = "Preparing directories..."
        };

        progress.Report(progressInfo);

        var inDirInfo = new DirectoryInfo(context.UserConfig.InputRomsDirectory);
        var outDirInfo = new DirectoryInfo(context.UserConfig.OutputRomsDirectory);
        var dirStyle = context.UserConfig.DirStructureStyle;

        var expectedDirs = context.GetSystems().Select(s =>
        {
            var dirName = s.GetDirName(dirStyle);

            if (string.IsNullOrEmpty(dirName))
                throw new Exception($"Invalid rom set dir name for {s.Name} and style {dirStyle}");

            return dirName;
        }).ToImmutableHashSet();

        inDirInfo.Create();
        outDirInfo.Create();

        // Iterate output dir subdirs and move all unexpected subdirs to input
        foreach (var outSubDir in outDirInfo.GetDirectories())
            if (!expectedDirs.Contains(outSubDir.Name))
                outSubDir.MoveTo(FileUtils.UniquePath(Path.Combine(inDirInfo.FullName, outSubDir.Name)));

        var filesInDb = context
            .GetSystems()
            .SelectMany(s => s.Games)
            .SelectMany(g => g.Roms)
            .SelectMany(r => r.RomFiles)
            .Select(rf => _romStorageService.GetAbsolutePath(rf))
            .ToImmutableHashSet();

        // Iterate output dir recursively and move all files not linked to Roms to input
        var removedRoms = 0;
        foreach (var file in outDirInfo.GetAllFilesRecursive().Select(f => new FileInfo(f)))
            if (!filesInDb.Contains(file.FullName))
            {
                var parentDir = new DirectoryInfo(Path.Combine(inDirInfo.FullName, file.Directory?.Name ?? ""));
                parentDir.Create();

                var destPath = FileUtils.UniquePath(Path.Combine(parentDir.FullName, file.Name));
                file.MoveTo(destPath);
                ++removedRoms;
            }

        // Iterate all expected dirs and create missing ones
        foreach (var expDir in expectedDirs) outDirInfo.CreateSubdirectory(expDir);

        return removedRoms;
    }

    private async Task<int> MatchToRom(IProgress<RomSetGeneratorProgress> progress, CancellationToken cancellationToken)
    {
        var romsDict = context.GetRomsDictionary();

        RomSetGeneratorProgress progressInfo = new();

        var inDirInfo = new DirectoryInfo(context.UserConfig.InputRomsDirectory);
        var outDirInfo = new DirectoryInfo(context.UserConfig.OutputRomsDirectory);
        var dirStyle = context.UserConfig.DirStructureStyle;

        var totalSystems = context.GetSystems().Count();
        var systemsToProcess = context.GetCheckedSystems().Where(s => s.GetGamesMatchingFilter().Any()).ToList();
        var totalProgressStep = totalSystems == 0 || systemsToProcess.Count == 0
            ? 0.0
            : 100.0 / systemsToProcess.Count;

        var inFiles = inDirInfo.GetAllFilesRecursive().ToHashSet();

        var addedRoms = 0;
        var matcherCache = new MatcherCache();
        foreach (var system in systemsToProcess)
        {
            var gameSystemDir = system.GetDirName(dirStyle);

            var matcher = matcherFactory.CreateMatcher(romsDict, system, settingsManager.Settings, matcherCache);

            HashSet<string> movedFiles = [];

            var systemProgressStep = inFiles.Count == 0 ? 0.0 : 100.0 / inFiles.Count;

            progressInfo.currentSystem = $"Processing {system.Name}";
            progressInfo.systemProgress = 0;

            foreach (var file in inFiles)
            {
                var fileInfo = new FileInfo(file);
                if (!fileInfo.Exists) continue;

                if (cancellationToken.IsCancellationRequested)
                {
                    progressInfo.currentSystem = "Operation cancelled by user";
                    progressInfo.currentFile = "";
                    progressInfo.totalProgress = 0;
                    progressInfo.systemProgress = 0;
                    progress.Report(progressInfo);
                    return addedRoms;
                }

                progressInfo.currentFile = file;
                progress.Report(progressInfo);

                try
                {
                    var (rom, romFiles) = matcher.FindRom(fileInfo);


                    // If rom was found, move it to proper outut subdir and update rom file path
                    if (rom != null)
                    {
                        // If rom has multiple files, create subdir for them
                        var romSubdir = romFiles.Count > 1 ? Path.GetFileNameWithoutExtension(romFiles[0]) : "";

                        foreach (var romFile in romFiles.Select(f => new FileInfo(f)))
                        {
                            var originalPath = romFile.FullName;
                            var outRelPath = string.IsNullOrEmpty(romSubdir)
                                ? romFile.Name
                                : Path.Combine(romSubdir, romFile.Name);
                            var outAbsPath = Path.Combine(outDirInfo.FullName, gameSystemDir, outRelPath);

                            var crc32 = await ComputeCrc32(originalPath);

                            var outFileInfo = new FileInfo(outAbsPath);
                            outFileInfo.Directory?.Create();

                            romFile.MoveTo(outAbsPath, true);
                            movedFiles.Add(originalPath);
                            movedFiles.Add(file);
                            rom.AddRomFile(outRelPath, crc32);
                        }

                        addedRoms++;
                    }
                }
                catch (Exception ex)
                {
                    progressInfo.exceptions.Add(ex.Message);
                }


                progressInfo.systemProgress += systemProgressStep;
            }

            inFiles = [.. inFiles.Except(movedFiles)];

            progressInfo.totalProgress += totalProgressStep;
        }

        inDirInfo.CleanEmptySubdirs();

        progressInfo.totalProgress = 100;
        progressInfo.systemProgress = 100;
        progressInfo.currentSystem = "Done";
        progressInfo.currentFile = "";
        progress.Report(progressInfo);

        return addedRoms;
    }

    private static async Task<uint> ComputeCrc32(string romPath)
    {
        if (string.Equals(Path.GetExtension(romPath), ".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var archive = ZipFile.OpenRead(romPath);
            if (archive.Entries.Count == 0)
                throw new InvalidDataException($"Zip archive '{romPath}' contains no entries.");

            return archive.Entries[0].Crc32;
        }

        using var file = File.OpenRead(romPath);
        return await Patcher.ComputeChecksum(file);
    }
}