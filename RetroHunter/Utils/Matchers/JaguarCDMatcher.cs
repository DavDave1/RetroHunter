using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using DiskReader;
using RetroHunter.Models;

namespace RetroHunter.Utils.Matchers;

public class JaguarCDMatcher(
    GameSystem system,
    Dictionary<string, Rom> romsDictionary,
    MatcherCache? cache = null,
    IDiskImageFactory? diskImageFactory = null)
    : MatcherBase(system, romsDictionary, cache)
{
    private static readonly string HEADER_ID = "ATARI APPROVED DATA HEADER ATRI ";
    private static readonly string HEADER_ID_BS = "TARA IPARPVODED TA AEHDAREA RT I";
    private readonly IDiskImageFactory _diskImageFactory = diskImageFactory ?? DiskImageFactory.Default;

    public override (Rom?, List<string>) FindRom(FileInfo file)
    {
        if (!MatchesExtension(file)) return (null, [file.FullName]);

        using var cdImage = _diskImageFactory.Open(file.FullName, DiskImage.ReadMode.TreatAudioTracksAsData);

        var buffer = new byte[2352];
        if (!cdImage.ReadDataRaw(buffer, 0, 0, 2)) return (null, [file.FullName]);

        // Search header start by matching header id
        var headerIDStart = 64;
        var byteswapped = false;
        var headerFound = false;

        for (; headerIDStart < buffer.Length - HEADER_ID.Length - 12; headerIDStart++)
        {
            var headerId = Encoding.ASCII.GetString(buffer, headerIDStart, HEADER_ID.Length);

            if (headerId == HEADER_ID)
            {
                headerFound = true;
                break;
            }

            if (headerId == HEADER_ID_BS)
            {
                byteswapped = true;
                headerFound = true;
                break;
            }
        }

        if (!headerFound) return (null, [file.FullName]);

        // Boot code size is 4 bytes after header id
        var bootCodeSizeStart = headerIDStart + HEADER_ID.Length + 4;
        var bootCodeSize = ParseBigEndian(buffer[bootCodeSizeStart..], byteswapped);

        // Boot code starts after boot code size, hash final part of sector 0 buffer
        var bootCodeStart = bootCodeSizeStart + 4;
        var remainingInFirstSector = (uint)(buffer.Length - bootCodeStart);

        if (byteswapped) ByteSwapBuffer(buffer);

        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.MD5);

        var firstChunkSize = (int)Math.Min(bootCodeSize, remainingInFirstSector);
        hasher.AppendData(buffer.AsSpan(bootCodeStart, firstChunkSize));

        // And continue reading boot code from next sectors
        var sizeToRead = bootCodeSize > remainingInFirstSector ? bootCodeSize - remainingInFirstSector : 0;
        uint sector = 1;
        while (sizeToRead > 0)
        {
            var readSize = Math.Min((uint)buffer.Length, sizeToRead);

            var readOk = cdImage.ReadDataRaw(buffer, sector, 0, 2);

            if (!readOk) return (null, [file.FullName]);

            if (byteswapped) ByteSwapBuffer(buffer);

            hasher.AppendData(buffer.AsSpan(0, (int)readSize));
            sizeToRead -= readSize;
            sector++;
        }

        var hash = Convert.ToHexStringLower(hasher.GetHashAndReset());

        var rom = MatchRomByHash(hash);

        return (rom, cdImage.GetAllTrackFiles());
    }

    private static uint ParseBigEndian(byte[] buffer, bool byteswapped)
    {
        return (uint)
            (byteswapped
                ? (buffer[1] << 24) | (buffer[0] << 16) | (buffer[3] << 8) | buffer[2]
                : (buffer[0] << 24) | (buffer[1] << 16) | (buffer[2] << 8) | buffer[3]);
    }

    private static void ByteSwapBuffer(byte[] buffer)
    {
        for (var i = 1; i < buffer.Length; i += 2)
        {
            var tmp = buffer[i];
            buffer[i] = buffer[i - 1];
            buffer[i - 1] = tmp;
        }
    }
}