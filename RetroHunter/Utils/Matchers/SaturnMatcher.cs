using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using RetroHunter.Models;
using static RetroHunter.Models.GameSystemData;


namespace RetroHunter.Utils.Matchers;

public class SegaSaturnAndCDMatcher(
    GameSystem system,
    Dictionary<string, Rom> romsDictionary,
    MatcherCache? cache = null,
    IDiskImageFactory? diskImageFactory = null)
    : MatcherBase(system, romsDictionary, cache)
{
    private static readonly string SEGACD_IDENTIFIER = "SEGADISCSYSTEM";
    private static readonly string SATURN_IDENTIFIER = "SEGA SEGASATURN";

    private readonly IDiskImageFactory _diskImageFactory = diskImageFactory ?? DiskImageFactory.Default;
    private readonly GameSystem _gameSystem = system;

    public override (Rom?, List<string>) FindRom(FileInfo file)
    {
        if (!MatchesExtension(file)) return (null, [file.FullName]);

        using var cdImage = _diskImageFactory.Open(file.FullName);

        var volumeHeader = cdImage.GetVolumeHeader();

        if (volumeHeader == null) return (null, [file.FullName]);


        if (_gameSystem.GameSystemType == GameSystemType.Saturn)
        {
            var identifier = Encoding.ASCII.GetString(volumeHeader.AsSpan()[..SATURN_IDENTIFIER.Length]);
            if (identifier != SATURN_IDENTIFIER) return (null, [file.FullName]);
        }
        else if (_gameSystem.GameSystemType == GameSystemType.SegaCD)
        {
            var identifier = Encoding.ASCII.GetString(volumeHeader.AsSpan()[..SEGACD_IDENTIFIER.Length]);
            if (identifier != SEGACD_IDENTIFIER) return (null, [file.FullName]);
        }
        else
        {
            throw new ArgumentException(
                $"Invalid game system type {_gameSystem.GameSystemType} for SegaSaturnCDMatcher");
        }

        var hash = MD5.HashData(volumeHeader[..512]);
        var rom = MatchRomByHash(Convert.ToHexStringLower(hash));

        return (rom, cdImage.GetAllTrackFiles());
    }
}