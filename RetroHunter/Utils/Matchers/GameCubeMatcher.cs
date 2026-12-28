using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using RetroHunter.Models;

namespace RetroHunter.Utils.Matchers;

// From https://github.com/RetroAchievements/rcheevos/blob/cd90a87e50458a1520b6eb46d4b2eb97661ad1e1/src/rhash/hash.c#L2287
public class GameCubeMatcher(
    GameSystem system,
    Dictionary<string, Rom> romsDictionary,
    string dolphinToolExe,
    MatcherCache? cache = null)
    : MatcherBase(system, romsDictionary, cache)
{
    private const int BASE_HEADER_SIZE = 0x2440;
    private const int APPLOADER_HEADER_SIZE = 0x20;

    private const int MAX_HEADER_SIZE = 1024 * 1024;

    private static readonly byte[] DISC_IDENTIFIER = [0xC2, 0x33, 0x9F, 0x3D];

    public override (Rom?, List<string>) FindRom(FileInfo file)
    {
        if (File.Exists(dolphinToolExe)) return FindRomWithTool(file);

        return FindRomOld(file);
    }

    private (Rom?, List<string>) FindRomWithTool(FileInfo file)
    {
        if (!MatchesExtension(file)) return (null, [file.FullName]);

        var startInfo = new ProcessStartInfo
        {
            FileName = dolphinToolExe,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("verify");
        startInfo.ArgumentList.Add("-i");
        startInfo.ArgumentList.Add(file.FullName);
        startInfo.ArgumentList.Add("-a");
        startInfo.ArgumentList.Add("rchash");

        using var process = new Process
        {
            StartInfo = startInfo
        };

        process.Start();
        var hash = process.StandardOutput.ReadLine() ?? "";
        _ = process.StandardOutput.ReadToEnd();
        process.WaitForExit();

        var rom = MatchRomByHash(hash);

        return (rom, [file.FullName]);
    }

    // Old method for matching rom, only supports reading non compressed iso files
    private (Rom?, List<string>) FindRomOld(FileInfo file)
    {
        var (opened, _) = OpenScoped(file, true);

        if (opened == null) return (null, []);

        using (opened)
        {
            var fileStream = opened.Stream;

            fileStream.Seek(0x1C, SeekOrigin.Begin);

            var buffer = new byte[4];

            fileStream.ReadExactly(buffer);

            if (!buffer.SequenceEqual(DISC_IDENTIFIER)) return (null, []);

            fileStream.Seek(BASE_HEADER_SIZE + 0x14, SeekOrigin.Begin);

            fileStream.ReadExactly(buffer);
            var apploaderBodySize = BitConverter.ToUInt32(buffer.Reverse().ToArray());

            fileStream.ReadExactly(buffer);
            var apploaderTrailerSize = BitConverter.ToUInt32(buffer.Reverse().ToArray());

            var diskHeaderSize = BASE_HEADER_SIZE + APPLOADER_HEADER_SIZE + apploaderBodySize + apploaderTrailerSize;
            diskHeaderSize = Math.Min(diskHeaderSize, MAX_HEADER_SIZE);

            var headerBuffer = new byte[diskHeaderSize];

            fileStream.Seek(0, SeekOrigin.Begin);
            fileStream.ReadExactly(headerBuffer);

            var headerSize = headerBuffer[0x420..0x424];
            var dolInfoAddress = BitConverter.ToUInt32(headerSize.Reverse().ToArray());

            fileStream.Seek(dolInfoAddress, SeekOrigin.Begin);

            var addrBuffer = new byte[0xD8];

            fileStream.ReadExactly(addrBuffer);

            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.MD5);

            hasher.AppendData(headerBuffer);

            for (var i = 0; i < 18; ++i)
            {
                var offsetStartIndex = i * 4;
                var offsetEndIndex = offsetStartIndex + 4;

                var offset = addrBuffer[offsetStartIndex..offsetEndIndex];
                var dolOffset = BitConverter.ToUInt32(offset.Reverse().ToArray());

                var sizeStartIndex = 0x90 + i * 4;
                var sizeEndIndex = sizeStartIndex + 4;

                var size = addrBuffer[sizeStartIndex..sizeEndIndex];
                var dolSize = BitConverter.ToUInt32(size.Reverse().ToArray());

                var dolBuffer = new byte[dolSize];

                fileStream.Seek(dolOffset, SeekOrigin.Begin);
                fileStream.ReadExactly(dolBuffer);

                hasher.AppendData(dolBuffer);
            }

            var hash = Convert.ToHexStringLower(hasher.GetHashAndReset());

            var rom = MatchRomByHash(hash);

            return (rom, [file.FullName]);
        }
    }
}