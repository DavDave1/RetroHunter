using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using RetroHunter.Models;
using RomPatcher;

namespace RetroHunter.Services;

public class Chdman(
    ILogger? logger,
    string exePath,
    IProcessRunner? processRunner = null,
    IRomStorageService? romStorageService = null) : ICompressService
{
    public enum CompressType
    {
        CD = 0,
        DVD
    }

    private readonly IProcessRunner _processRunner = processRunner ?? new SystemProcessRunner();
    private readonly IRomStorageService _romStorageService = romStorageService ?? RomStorageService.Default;

    public async Task CompressRom(UserConfig config, Rom rom, IProgress<CompressProgress>? progress = null)
    {
        if (!Path.Exists(exePath))
            throw new Exception($"chdman exe not found at {exePath}");

        var inputFile = rom.RomFiles.FirstOrDefault(rf =>
            string.Equals(Path.GetExtension(rf.FilePath), ".cue", StringComparison.OrdinalIgnoreCase));
        var compressType = CompressType.CD;

        if (inputFile == null)
        {
            inputFile = rom.RomFiles.FirstOrDefault(rf =>
                string.Equals(Path.GetExtension(rf.FilePath), ".iso", StringComparison.OrdinalIgnoreCase));
            compressType = CompressType.DVD;
        }

        if (inputFile == null)
            throw new ArgumentException("Unsupported input");

        var inputAbsPath = _romStorageService.GetAbsolutePath(inputFile);
        var outFilePath = Path.ChangeExtension(inputFile.FilePath, ".chd");
        var outAbsPath = Path.ChangeExtension(inputAbsPath, ".chd");

        await Compress(compressType, inputAbsPath, outAbsPath, progress);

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

    public async Task Compress(CompressType compressType, string inputPath, string outputPath,
        IProgress<CompressProgress>? progress = null)
    {
        var args = BuildArguments(compressType, inputPath, outputPath);
        logger?.LogInformation("Launching {exePath} with args: {args}", exePath, string.Join(" ", args));

        var exitCode = await _processRunner.RunAsync(
            exePath,
            args,
            onStandardOutput: line => logger?.LogInformation("chdman out: {data}", line),
            onStandardError: line =>
            {
                logger?.LogInformation("chdman out: {data}", line);

                if (progress != null && TryParseProgress(line, out var percent))
                    progress.Report(new CompressProgress { Percent = percent });
            });

        if (exitCode != 0)
            throw new Exception($"Chdman ended with error {exitCode}");
    }

    public static bool TryParseProgress(string? line, out float percent)
    {
        percent = 0;
        if (string.IsNullOrEmpty(line))
            return false;

        const string compressingPrefix = "Compressing,";
        if (line.StartsWith(compressingPrefix, StringComparison.Ordinal))
        {
            var span = line.AsSpan(compressingPrefix.Length).TrimStart();
            var percentIndex = span.IndexOf('%');
            var numberSpan = percentIndex >= 0
                ? span[..percentIndex].Trim()
                : span.IndexOf(' ') is var spaceIndex && spaceIndex >= 0
                    ? span[..spaceIndex]
                    : span;

            if (float.TryParse(numberSpan, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                && float.IsFinite(parsed))
            {
                percent = parsed;
                return true;
            }

            return false;
        }

        if (line.StartsWith("Compression complete", StringComparison.Ordinal))
        {
            percent = 100;
            return true;
        }

        return false;
    }

    private static IReadOnlyList<string> BuildArguments(CompressType compressType, string inputPath, string outputPath)
    {
        return
        [
            compressType == CompressType.CD ? "createcd" : "createdvd",
            "-i", inputPath,
            "-o", outputPath,
            "-f"
        ];
    }
}