using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using RetroHunter.Models;

namespace RetroHunter.Utils.Matchers;

public class PspMatcher(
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