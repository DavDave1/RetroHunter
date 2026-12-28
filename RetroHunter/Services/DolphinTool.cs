using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using RetroHunter.Models;
using RomPatcher;

namespace RetroHunter.Services;

public class DolphinTool(
    ILogger<DolphinTool> logger,
    string exePath,
    IProcessRunner? processRunner = null,
    IRomStorageService? romStorageService = null) : ICompressService
{
    private readonly IProcessRunner _processRunner = processRunner ?? new SystemProcessRunner();
    private readonly IRomStorageService _romStorageService = romStorageService ?? RomStorageService.Default;

    public async Task CompressRom(UserConfig config, Rom rom, IProgress<CompressProgress>? progress = null)
    {
        if (!Path.Exists(exePath))
            throw new Exception($"DolphinTool exe not found at {exePath}");

        var inputFile = rom.RomFiles.FirstOrDefault();

        if (inputFile == null)
            throw new ArgumentException($"ROM {rom.RaName} is missing file");

        var inputAbsPath = _romStorageService.GetAbsolutePath(inputFile);
        var outFilePath = Path.ChangeExtension(inputFile.FilePath, ".rvz");
        var outAbsPath = Path.ChangeExtension(inputAbsPath, ".rvz");

        await Compress(inputAbsPath, outAbsPath, progress);

        if (!File.Exists(outAbsPath))
            throw new FileNotFoundException(
                $"Expected compressed output file was not created at {outAbsPath}",
                outAbsPath);

        uint crc32;
        await using (var outStream = File.OpenRead(outAbsPath))
        {
            crc32 = await Patcher.ComputeChecksum(outStream);
        }

        var outFullPath = Path.GetFullPath(outAbsPath);
        foreach (var file in rom.RomFiles)
        {
            var absPath = _romStorageService.GetAbsolutePath(file);
            if (!string.Equals(Path.GetFullPath(absPath), outFullPath, StringComparison.OrdinalIgnoreCase)
                && File.Exists(absPath))
            {
                File.Delete(absPath);
            }
        }

        rom.RomFiles.Clear();
        rom.AddRomFile(outFilePath, crc32);
    }

    public async Task Compress(string inputPath, string outputPath, IProgress<CompressProgress>? progress = null)
    {
        progress?.Report(new CompressProgress { Percent = 0 });

        var args = BuildArguments(inputPath, outputPath);
        logger.LogInformation("Launching {exePath} with args: {args}", exePath, string.Join(" ", args));

        var exitCode = await _processRunner.RunAsync(
            exePath,
            args,
            onStandardOutput: line => logger.LogInformation("DolphinTool out: {data}", line),
            onStandardError: line => logger.LogWarning("DolphinTool err: {data}", line));

        if (exitCode != 0)
            throw new Exception($"DolphinTool ended with error {exitCode}");

        progress?.Report(new CompressProgress { Percent = 100 });
    }

    private static IReadOnlyList<string> BuildArguments(string inputPath, string outputPath)
    {
        return
        [
            "convert",
            "-i", inputPath,
            "-o", outputPath,
            "-f", "rvz",
            "-c", "zstd",
            "-l", "19",
            "-b", "131072"
        ];
    }
}