using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using RetroHunter.Models;

namespace RetroHunter.Utils.Matchers;

public class FileNameHashMatcher(GameSystem system, Dictionary<string, Rom> romsDictionary, MatcherCache? cache = null)
    : MatcherBase(system, romsDictionary, cache)
{
    public override (Rom?, List<string>) FindRom(FileInfo file)
    {
        return FindRom(file.Name, file.FullName);
    }

    public (Rom?, List<string>) FindRom(string fileName, string? fullPath = null)
    {
        var baseName = Path.GetFileNameWithoutExtension(fileName);

        var hash = Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(baseName)));

        return (MatchRomByHash(hash), [fullPath ?? fileName]);
    }
}