using System.Collections.Generic;
using System.IO;
using RetroHunter.Models;

namespace RetroHunter.Utils.Matchers;

public class NullMatcher(GameSystem system, Dictionary<string, Rom> romsDictionary)
    : MatcherBase(system, romsDictionary)
{
    public override (Rom?, List<string>) FindRom(FileInfo file)
    {
        return (null, [file.FullName]);
    }
}