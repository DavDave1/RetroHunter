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
            var hasHeader = CheckHeader(opened.Stream);

            if (hasHeader)
            {
                for (var i = 0; i < SkipSize; i++)
                    if (opened.Stream.ReadByte() == -1)
                        break;
            }
            else if (opened.Stream.CanSeek)
            {
                opened.Stream.Seek(0, SeekOrigin.Begin);
            }
            else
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

    private bool CheckHeader(Stream fileStream)
    {
        var buffer = new byte[HeaderTags[0].Length];
        fileStream.ReadExactly(buffer, 0, buffer.Length);

        return HeaderTags.Any(tag => buffer.SequenceEqual(tag));
    }
}