using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using RetroHunter.Models;

namespace RetroHunter.Utils.Matchers;

public abstract class MatcherBase(GameSystem system, Dictionary<string, Rom> romsDictionary)
{
    private readonly ConcurrentDictionary<string, string> _archivesInnerExtensionCache = new(StringComparer.Ordinal);

    private ZipArchive? _openArchive;
    private Stream? _openStream;
    protected GameSystem System => system;

    public abstract (Rom?, List<string>) FindRom(FileInfo file);

    protected Rom? MatchRomByHash(string hash)
    {
        return romsDictionary.GetValueOrDefault(hash);
    }

    protected sealed class OpenedFile(Stream stream, ZipArchive? archive = null) : IDisposable
    {
        public Stream Stream { get; } = stream;

        public void Dispose()
        {
            Stream.Dispose();
            archive?.Dispose();
        }
    }

    protected (OpenedFile?, string) OpenScoped(FileInfo file, bool matchExtension = false)
    {
        var sizeLimit = system.GameSystemType.RomSizeLimit();

        if (sizeLimit > 0 && sizeLimit < GetFileSize(file)) return (null, "");

        if (IsCompressed(file)) return OpenArchiveScoped(file, matchExtension);

        if (matchExtension && !MatchesExtension(file.Extension)) return (null, "");

        return (new OpenedFile(file.OpenRead()), file.Extension);
    }

    protected (Stream?, string) Open(FileInfo file, bool matchExtension = false)
    {
        Close();

        var sizeLimit = system.GameSystemType.RomSizeLimit();

        if (sizeLimit > 0 && sizeLimit < GetFileSize(file)) return (null, "");

        if (IsCompressed(file)) return OpenArchive(file, matchExtension);

        if (matchExtension && !MatchesExtension(file.Extension)) return (null, "");

        _openStream = file.OpenRead();
        return (_openStream, file.Extension);
    }


    protected void Close()
    {
        _openStream?.Dispose();
        _openStream = null;
        _openArchive?.Dispose();
        _openArchive = null;
    }

    protected static long GetFileSize(FileInfo file)
    {
        if (IsCompressed(file))
        {
            using var archive = ZipFile.OpenRead(file.FullName);
            return archive.Entries.FirstOrDefault()?.Length ?? 0;
        }

        return file.Length;
    }

    protected bool MatchesExtension(FileInfo file)
    {
        return MatchesExtension(file.Extension);
    }

    protected bool MatchesExtension(string extension)
    {
        return system.SupportedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
    }

    private (OpenedFile?, string) OpenArchiveScoped(FileInfo file, bool matchExtension = false)
    {
        if (matchExtension && _archivesInnerExtensionCache.TryGetValue(file.FullName, out var cachedExtension) &&
            !MatchesExtension(cachedExtension))
            return (null, "");

        var archive = ZipFile.OpenRead(file.FullName);
        try
        {
            var firstEntry = archive.Entries.FirstOrDefault();
            if (firstEntry == null)
            {
                archive.Dispose();
                return (null, "");
            }

            var extension = Path.GetExtension(firstEntry.FullName).ToLowerInvariant();
            _archivesInnerExtensionCache[file.FullName] = extension;

            if (matchExtension && !MatchesExtension(extension))
            {
                archive.Dispose();
                return (null, "");
            }

            return (new OpenedFile(firstEntry.Open(), archive), extension);
        }
        catch
        {
            archive.Dispose();
            throw;
        }
    }

    private (Stream?, string) OpenArchive(FileInfo file, bool matchExtension = false)
    {
        if (matchExtension && _archivesInnerExtensionCache.TryGetValue(file.FullName, out var cachedExtension) &&
            !MatchesExtension(cachedExtension))
            return (null, "");

        var archive = ZipFile.OpenRead(file.FullName);
        try
        {
            var firstEntry = archive.Entries.FirstOrDefault();
            if (firstEntry == null)
            {
                archive.Dispose();
                return (null, "");
            }

            var extension = Path.GetExtension(firstEntry.FullName).ToLowerInvariant();
            _archivesInnerExtensionCache[file.FullName] = extension;

            if (matchExtension && !MatchesExtension(extension))
            {
                archive.Dispose();
                return (null, "");
            }

            _openArchive = archive;
            _openStream = firstEntry.Open();

            return (_openStream, extension);
        }
        catch
        {
            archive.Dispose();
            throw;
        }
    }

    private static bool IsCompressed(FileInfo file)
    {
        return string.Equals(file.Extension, ".zip", StringComparison.OrdinalIgnoreCase);
    }
}