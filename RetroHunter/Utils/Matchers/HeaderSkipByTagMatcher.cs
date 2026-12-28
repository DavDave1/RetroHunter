using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RetroHunter.Models;

namespace RetroHunter.Utils.Matchers;

public abstract class HeaderSkipByTagMatcher(
    GameSystem system,
    Dictionary<string, Rom> romsDictionary,
    MatcherCache? cache = null)
    : Md5Matcher(system, romsDictionary, cache)
{
    public abstract int SkipSize { get; }

    public abstract List<byte[]> HeaderTags { get; }

    public override (Rom?, List<string>) FindRom(FileInfo file)
    {
        var (opened, extension) = OpenScoped(file, true);
        if (opened == null) return (null, [file.FullName]);

        string hash;
        try
        {
            if (!SkipHeaderOrRewind(opened.Stream))
            {
                opened.Dispose();
                (opened, extension) = OpenScoped(file, true);
                if (opened == null) return (null, [file.FullName]);
            }

            hash = ComputeHash(opened.Stream, extension);
        }
        finally
        {
            opened?.Dispose();
        }

        var rom = MatchRomByHash(hash);

        return (rom, [file.FullName]);
    }

    public override (Rom?, List<string>) FindRom(Stream fileStream, string fileName)
    {
        var extension = Path.GetExtension(fileName);
        if (!MatchesExtension(extension)) return (null, [fileName]);

        var sizeLimit = System.GameSystemType.RomSizeLimit();
        if (sizeLimit > 0 && fileStream.CanSeek && sizeLimit < fileStream.Length)
            return (null, [fileName]);

        if (!SkipHeaderOrRewind(fileStream))
            throw new NotSupportedException(
                "Non-seekable stream without a matching header cannot be rewound.");

        var hash = ComputeHash(fileStream, extension);
        var rom = MatchRomByHash(hash);

        return (rom, [fileName]);
    }

    private bool SkipHeaderOrRewind(Stream fileStream)
    {
        var hasHeader = CheckHeader(fileStream);

        if (hasHeader)
        {
            for (var i = 0; i < SkipSize; i++)
                if (fileStream.ReadByte() == -1)
                    break;
            return true;
        }

        if (fileStream.CanSeek)
        {
            fileStream.Seek(0, SeekOrigin.Begin);
            return true;
        }

        return false;
    }

    private bool CheckHeader(Stream fileStream)
    {
        var buffer = new byte[HeaderTags[0].Length];
        fileStream.ReadExactly(buffer, 0, buffer.Length);

        return HeaderTags.Any(tag => buffer.SequenceEqual(tag));
    }
}