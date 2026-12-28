using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using RetroHunter.Models;

namespace RetroHunter.Utils.Matchers;

public class Md5Matcher(GameSystem system, Dictionary<string, Rom> romsDictionary, MatcherCache? cache = null)
    : MatcherBase(system, romsDictionary, cache)
{
    protected virtual bool CacheHash { get; } = true;

    public override (Rom?, List<string>) FindRom(FileInfo file)
    {
        var hash = CacheHash ? Cache.Md5Hashes.GetValueOrDefault(file.FullName) : null;

        if (string.IsNullOrEmpty(hash))
        {
            var (opened, extension) = OpenScoped(file, true);
            if (opened == null) return (null, [file.FullName]);
            using (opened)
            {
                hash = ComputeHash(opened.Stream, extension);
            }
        }

        var rom = MatchRomByHash(hash);

        if (rom == null && CacheHash) Cache.Md5Hashes[file.FullName] = hash;

        return (rom, [file.FullName]);
    }

    protected virtual string ComputeHash(Stream fileStream, string extension)
    {
        return Convert.ToHexStringLower(MD5.HashData(fileStream));
    }
}