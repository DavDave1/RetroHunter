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
            hash = ComputeHashWithHeaderSkip(opened.Stream, extension, GetFileSize(file));
        }

        var rom = MatchRomByHash(hash);

        return (rom, [file.FullName]);
    }

    public override (Rom?, List<string>) FindRom(Stream fileStream, string fileName)
    {
        var extension = Path.GetExtension(fileName);
        if (!MatchesExtension(extension)) return (null, [fileName]);

        var fileSize = fileStream.Length;
        var sizeLimit = System.GameSystemType.RomSizeLimit();
        if (sizeLimit > 0 && sizeLimit < fileSize) return (null, [fileName]);

        var hash = ComputeHashWithHeaderSkip(fileStream, extension, fileSize);
        var rom = MatchRomByHash(hash);

        return (rom, [fileName]);
    }

    private string ComputeHashWithHeaderSkip(Stream fileStream, string extension, long fileSize)
    {
        var remainderSize = fileSize % MultipleSize;
        var hasHeader = remainderSize >= 512;

        if (hasHeader)
        {
            var buffer = new byte[512];
            fileStream.ReadExactly(buffer, 0, buffer.Length);
        }

        return ComputeHash(fileStream, extension);
    }
}