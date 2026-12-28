using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using RetroHunter.Models;

namespace RetroHunter.Utils.Matchers;

public class PcEngineCDMatcher(
    GameSystem system,
    Dictionary<string, Rom> romsDictionary,
    MatcherCache? cache = null,
    IDiskImageFactory? diskImageFactory = null)
    : MatcherBase(system, romsDictionary, cache)
{
    private static readonly string HEADER_ID = "PC Engine CD-ROM SYSTEM";
    private readonly IDiskImageFactory _diskImageFactory = diskImageFactory ?? DiskImageFactory.Default;

    public override (Rom?, List<string>) FindRom(FileInfo file)
    {
        if (!MatchesExtension(file)) return (null, [file.FullName]);

        using var cdImage = _diskImageFactory.Open(file.FullName);

        var header = new byte[128];
        cdImage.ReadDataRaw(header, 1, 0);

        var headerIDStart = 32;
        var headerIDEnd = 32 + HEADER_ID.Length;

        var headerId = Encoding.ASCII.GetString(header[headerIDStart..headerIDEnd]);

        if (headerId != HEADER_ID) return (null, [file.FullName]);


        var bootCodeSector = (uint)((header[0] << 16) | (header[1] << 8) | header[2]);
        var bootCodeLength = header[3];

        var bootCodeData = new byte[bootCodeLength * 2048];

        var readOk = cdImage.ReadDataRaw(bootCodeData, bootCodeSector, 0);

        if (!readOk) return (null, [file.FullName]);

        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        hasher.AppendData(header.AsSpan(106, 22)); // Disc title is in last 22 bytes of 128 bytes header
        hasher.AppendData(bootCodeData);

        var rom = MatchRomByHash(Convert.ToHexStringLower(hasher.GetHashAndReset()));

        return (rom, cdImage.GetAllTrackFiles());
    }
}