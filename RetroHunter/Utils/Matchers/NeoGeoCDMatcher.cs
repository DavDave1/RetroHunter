using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using RetroHunter.Models;

namespace RetroHunter.Utils.Matchers;

public class NeoGeoCDMatcher(
    GameSystem system,
    Dictionary<string, Rom> romsDictionary,
    MatcherCache? cache = null,
    IDiskImageFactory? diskImageFactory = null)
    : MatcherBase(system, romsDictionary, cache)
{
    private readonly IDiskImageFactory _diskImageFactory = diskImageFactory ?? DiskImageFactory.Default;

    public override (Rom?, List<string>) FindRom(FileInfo file)
    {
        if (!MatchesExtension(file)) return (null, [file.FullName]);

        using var cdImage = _diskImageFactory.Open(file.FullName);

        var iplData = cdImage.ReadFile("IPL.TXT");
        if (iplData == null) return (null, [file.FullName]);

        var prgBuffer = Array.Empty<byte>();
        foreach (var line in Encoding.UTF8.GetString(iplData).Split('\n'))
        {
            var fileName = line.Split(',').FirstOrDefault();

            if (fileName == null || !fileName.EndsWith(".PRG")) continue;

            var prgData = cdImage.ReadFile(fileName);

            if (prgData == null) return (null, [file.FullName]);

            prgBuffer = [.. prgBuffer, .. prgData];
        }

        var hash = MD5.HashData(prgBuffer);

        var rom = MatchRomByHash(Convert.ToHexStringLower(hash));

        return (rom, cdImage.GetAllTrackFiles());
    }
}