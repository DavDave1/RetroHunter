using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using RetroHunter.Models;

namespace RetroHunter.Utils.Matchers;

public class Md5Matcher(GameSystem system, Dictionary<string, Rom> romsDictionary) : MatcherBase(system, romsDictionary)
{
    // filepath to md5 hash cache
    private readonly ConcurrentDictionary<string, string> _hashesCache = new(StringComparer.Ordinal);

    protected virtual bool CacheHash { get; } = true;

    public override (Rom?, List<string>) FindRom(FileInfo file)
    {
        var hash = _hashesCache.GetValueOrDefault(file.FullName);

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

        if (rom == null && CacheHash) _hashesCache[file.FullName] = hash;

        return (rom, [file.FullName]);
    }

    protected virtual string ComputeHash(Stream fileStream, string extension)
    {
        return Convert.ToHexStringLower(MD5.HashData(fileStream));
    }
}