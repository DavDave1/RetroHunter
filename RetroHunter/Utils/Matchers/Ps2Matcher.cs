using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using RetroHunter.Models;

namespace RetroHunter.Utils.Matchers;

public class Ps2Matcher(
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

        var systemCnfData = cdImage.ReadFile("SYSTEM.CNF");

        if (systemCnfData == null) return (null, [file.FullName]);

        var systemCnf = Encoding.UTF8.GetString(systemCnfData);

        var bootLine = systemCnf.Split('\n').FirstOrDefault();

        if (bootLine == null) return (null, [file.FullName]);

        var exeFilePath = bootLine.Split("=").Last().Trim();

        var exeFileName = exeFilePath.Replace("cdrom0:\\", "").Replace(";1", "");

        var exeFileData = cdImage.ReadFile(exeFileName);

        if (exeFileData == null) return (null, [file.FullName]);

        var exeNameToHash = Encoding.ASCII.GetBytes(exeFileName);

        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        hasher.AppendData(exeNameToHash);
        hasher.AppendData(exeFileData);

        var rom = MatchRomByHash(Convert.ToHexStringLower(hasher.GetHashAndReset()));

        return (rom, cdImage.GetAllTrackFiles());
    }
}