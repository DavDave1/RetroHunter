using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using DiskReader;
using RetroHunter.Models;

namespace RetroHunter.Utils.Matchers;

public class ThreeDOMatcher(GameSystem system, Dictionary<string, Rom> romsDictionary, MatcherCache? cache = null)
    : MatcherBase(system, romsDictionary, cache)
{
    public override (Rom?, List<string>) FindRom(FileInfo file)
    {
        if (!MatchesExtension(file)) return (null, [file.FullName]);

        using var cdImage = new DiskImage(file.FullName);

        var launchMe = cdImage.ReadFile("LaunchMe");

        if (launchMe == null) return (null, [file.FullName]);

        var volumeHeader = cdImage.GetVolumeHeader();

        if (volumeHeader == null) return (null, [file.FullName]);

        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        hasher.AppendData(volumeHeader);
        hasher.AppendData(launchMe);

        var rom = MatchRomByHash(Convert.ToHexStringLower(hasher.GetHashAndReset()));

        return (rom, cdImage.GetAllTrackFiles());
    }
}