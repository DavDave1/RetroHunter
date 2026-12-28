using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using DiskReader;
using RetroHunter.Models;

namespace RetroHunter.Utils.Matchers;

public class PspMatcher(GameSystem system, Dictionary<string, Rom> romsDictionary, MatcherCache? cache = null)
    : MatcherBase(system, romsDictionary, cache)
{
    public override (Rom?, List<string>) FindRom(FileInfo file)
    {
        if (!MatchesExtension(file)) return (null, [file.FullName]);

        using var cdImage = new DiskImage(file.FullName);

        var paramSfoData = cdImage.ReadFile(@"PSP_GAME\PARAM.SFO");

        if (paramSfoData == null) return (null, [file.FullName]);

        var exeData = cdImage.ReadFile(@"PSP_GAME\SYSDIR\EBOOT.BIN");

        if (exeData == null) return (null, [file.FullName]);

        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        hasher.AppendData(paramSfoData);
        hasher.AppendData(exeData);

        var hash = Convert.ToHexStringLower(hasher.GetHashAndReset());
        var rom = MatchRomByHash(hash);

        return (rom, [file.FullName]);
    }
}