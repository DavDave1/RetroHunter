using System;
using System.Collections.Generic;
using System.IO;
using RetroHunter.Models;

namespace RetroHunter.Utils.Matchers;

public class N64Matcher(GameSystem system, Dictionary<string, Rom> romsDictionary) : Md5Matcher(system, romsDictionary)
{
    protected override bool CacheHash => false;

    protected override string ComputeHash(Stream fileStream, string extension)
    {
        if (extension == ".z64") return base.ComputeHash(fileStream, extension);

        if (extension == ".v64") // byte swapped
        {
            var data = new List<byte>();

            while (true)
            {
                var b0 = fileStream.ReadByte();
                var b1 = fileStream.ReadByte();

                if (b0 == -1 || b1 == -1) break;
                data.Add((byte)b1);
                data.Add((byte)b0);
            }

            return Convert.ToHexStringLower(_hasher.ComputeHash([.. data]));
        }

        if (extension == ".n64")
        {
            var data = new List<byte>();

            while (true)
            {
                var b0 = fileStream.ReadByte();
                var b1 = fileStream.ReadByte();
                var b2 = fileStream.ReadByte();
                var b3 = fileStream.ReadByte();

                if (b0 == -1 || b1 == -1 || b2 == -1 || b3 == -1) break;

                data.Add((byte)b3);
                data.Add((byte)b2);
                data.Add((byte)b1);
                data.Add((byte)b0);
            }

            return Convert.ToHexStringLower(_hasher.ComputeHash([.. data]));
        }

        return "";
    }
}