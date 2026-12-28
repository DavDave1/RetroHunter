using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using RetroHunter.Models;

namespace RetroHunter.Utils.Matchers;

public class NdsMatcher(GameSystem system, Dictionary<string, Rom> romsDictionary, MatcherCache? cache = null)
    : Md5Matcher(system, romsDictionary, cache)
{
    protected override bool CacheHash => false;

    // From https://github.com/libretro/RetroArch/blob/beceb88cd7d722b86057898c2f47ecad64a7b233/deps/rcheevos/src/rhash/hash.c#L2186
    protected override string ComputeHash(Stream fileStream, string extension)
    {
        const int NDS_HEADER_SIZE = 0x160;

        using var ms = new MemoryStream();
        fileStream.CopyTo(ms);
        var romData = ms.ToArray();

        if (romData.Length < NDS_HEADER_SIZE) return "";

        var headerStart = 0;

        if (romData[0] == 0x2E && romData[1] == 0x00 && romData[2] == 0x00 && romData[3] == 0xEA &&
            romData[0xB0] == 0x44 && romData[0xB1] == 0x46 && romData[0xB2] == 0x96 && romData[0xB3] == 0)
            headerStart = 0x22;

        var headerEnd = headerStart + NDS_HEADER_SIZE;

        var header = romData[headerStart..headerEnd];

        var arm9AddrStart = header[0x20] | (header[0x21] << 8) | (header[0x22] << 16) | (header[0x23] << 24);
        var arm9Size = header[0x2C] | (header[0x2D] << 8) | (header[0x2E] << 16) | (header[0x2F] << 24);
        var arm7AddrStart = header[0x30] | (header[0x31] << 8) | (header[0x32] << 16) | (header[0x33] << 24);
        var arm7Size = header[0x3C] | (header[0x3D] << 8) | (header[0x3E] << 16) | (header[0x3F] << 24);
        var iconAddrStart = header[0x68] | (header[0x69] << 8) | (header[0x6A] << 16) | (header[0x6B] << 24);

        /* sanity check - code blocks are typically less than 1MB each - assume not a DS ROM */
        if (arm9Size + arm7Size > 16 * 1024 * 1024) return "";

        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        hasher.AppendData(header);
        hasher.AppendData(romData.AsSpan(arm9AddrStart, arm9Size));
        hasher.AppendData(romData.AsSpan(arm7AddrStart, arm7Size));
        hasher.AppendData(romData.AsSpan(iconAddrStart, 0xA00));

        return Convert.ToHexStringLower(hasher.GetHashAndReset());
    }
}