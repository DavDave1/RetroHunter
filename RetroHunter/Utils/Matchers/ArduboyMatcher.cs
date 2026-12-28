using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using RetroHunter.Models;

namespace RetroHunter.Utils.Matchers;

public class ArduboyMatcher(GameSystem system, Dictionary<string, Rom> romsDictionary, MatcherCache? cache = null)
    : Md5Matcher(system, romsDictionary, cache)
{
    protected override bool CacheHash => false;

    protected override string ComputeHash(Stream fileStream, string extension)
    {
        const int bufferSize = 64 * 1024;
        var readBuffer = new byte[bufferSize];
        var writeBuffer = new byte[bufferSize];
        var prevWasCr = false;

        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.MD5);

        while (true)
        {
            var bytesRead = fileStream.Read(readBuffer, 0, readBuffer.Length);
            if (bytesRead == 0) break;

            var writeIndex = 0;
            for (var i = 0; i < bytesRead; i++)
            {
                var b = readBuffer[i];
                if (b == 0x0D)
                {
                    // replace \r or \r\n with \n
                    writeBuffer[writeIndex++] = 0x0A;
                    prevWasCr = true;
                }
                else if (b == 0x0A && prevWasCr)
                {
                    prevWasCr = false;
                }
                else
                {
                    writeBuffer[writeIndex++] = b;
                    prevWasCr = false;
                }
            }

            if (writeIndex > 0)
                hasher.AppendData(writeBuffer.AsSpan(0, writeIndex));
        }

        return Convert.ToHexStringLower(hasher.GetHashAndReset());
    }
}