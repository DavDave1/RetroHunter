using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using RetroHunter.Models;

namespace RetroHunter.Utils.Matchers;

public class DreamcastMatcher(
    GameSystem system,
    Dictionary<string, Rom> romsDictionary,
    MatcherCache? cache = null,
    IDiskImageFactory? diskImageFactory = null)
    : MatcherBase(system, romsDictionary, cache)
{
    private static readonly string DC_IDENTIFIER = "SEGA SEGAKATANA ";
    private readonly IDiskImageFactory _diskImageFactory = diskImageFactory ?? DiskImageFactory.Default;

    public override (Rom?, List<string>) FindRom(FileInfo file)
    {
        if (!MatchesExtension(file)) return (null, [file.FullName]);

        using var cdImage = _diskImageFactory.Open(file.FullName);

        var volumeHeader = cdImage.GetVolumeHeader();

        if (volumeHeader == null) return (null, [file.FullName]);

        var dcIdentifier = Encoding.ASCII.GetString(volumeHeader.AsSpan()[..16]);
        if (dcIdentifier != DC_IDENTIFIER) return (null, [file.FullName]);

        var bootFilename = Encoding.ASCII.GetString(volumeHeader.AsSpan(96..112)).Trim();

        var bootFileData = cdImage.ReadFile(bootFilename);

        if (bootFileData == null) return (null, [file.FullName]);

        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        hasher.AppendData(volumeHeader.AsSpan(0, 256));
        hasher.AppendData(bootFileData);

        var rom = MatchRomByHash(Convert.ToHexStringLower(hasher.GetHashAndReset()));

        return (rom, cdImage.GetAllTrackFiles());
    }
}