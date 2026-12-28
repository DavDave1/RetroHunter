using System.Collections.Generic;
using System.IO;
using RetroHunter.Models;

namespace RetroHunter.Utils.Matchers;

public abstract class HeaderSkipBySizeMatcher(
    GameSystem system,
    Dictionary<string, Rom> romsDictionary,
    MatcherCache? cache = null)
    : Md5Matcher(system, romsDictionary, cache)
{
    public abstract int MultipleSize { get; }

    public override (Rom?, List<string>) FindRom(FileInfo file)
    {
        var (opened, extension) = OpenScoped(file, true);
        if (opened == null) return (null, [file.FullName]);

        string hash;
        using (opened)
        {
            var remainderSize = GetFileSize(file) % MultipleSize;
            var hasHeader = remainderSize >= 512;

            if (hasHeader)
            {
                var buffer = new byte[512];
                opened.Stream.ReadExactly(buffer, 0, buffer.Length);
            }

            hash = ComputeHash(opened.Stream, extension);
        }

        var rom = MatchRomByHash(hash);

        return (rom, [file.FullName]);
    }
}