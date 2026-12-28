using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using RetroHunter.Models;

namespace RetroHunter.Utils.Matchers;

public class N64Matcher(GameSystem system, Dictionary<string, Rom> romsDictionary, MatcherCache? cache = null)
    : Md5Matcher(system, romsDictionary, cache)
{
    protected override bool CacheHash => false;

    protected override string ComputeHash(Stream fileStream, string extension)
    {
        if (string.Equals(extension, ".z64", StringComparison.OrdinalIgnoreCase))
            return base.ComputeHash(fileStream, extension);

        if (string.Equals(extension, ".v64", StringComparison.OrdinalIgnoreCase)) // byte swapped
            return ComputeSwappedHash(fileStream, 2);

        if (string.Equals(extension, ".n64", StringComparison.OrdinalIgnoreCase))
            return ComputeSwappedHash(fileStream, 4);

        return "";
    }

    private static string ComputeSwappedHash(Stream fileStream, int groupSize)
    {
        const int bufferSize = 64 * 1024;
        var readBuffer = new byte[bufferSize];
        var writeBuffer = new byte[bufferSize];
        var leftover = 0;

        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.MD5);

        while (true)
        {
            var bytesRead = fileStream.Read(readBuffer, leftover, readBuffer.Length - leftover);
            if (bytesRead == 0) break;

            var totalAvailable = leftover + bytesRead;
            var processCount = totalAvailable - totalAvailable % groupSize;

            if (groupSize == 2)
            {
                for (var i = 0; i < processCount; i += 2)
                {
                    writeBuffer[i] = readBuffer[i + 1];
                    writeBuffer[i + 1] = readBuffer[i];
                }
            }
            else
            {
                for (var i = 0; i < processCount; i += 4)
                {
                    writeBuffer[i] = readBuffer[i + 3];
                    writeBuffer[i + 1] = readBuffer[i + 2];
                    writeBuffer[i + 2] = readBuffer[i + 1];
                    writeBuffer[i + 3] = readBuffer[i];
                }
            }

            if (processCount > 0)
                hasher.AppendData(writeBuffer.AsSpan(0, processCount));

            leftover = totalAvailable - processCount;
            if (leftover > 0)
                Buffer.BlockCopy(readBuffer, processCount, readBuffer, 0, leftover);
        }

        return Convert.ToHexStringLower(hasher.GetHashAndReset());
    }
}