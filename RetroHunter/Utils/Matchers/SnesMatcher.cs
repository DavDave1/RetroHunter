using System.Collections.Generic;
using RetroHunter.Models;

namespace RetroHunter.Utils.Matchers;

public class SnesMatcher(GameSystem system, Dictionary<string, Rom> romsDictionary)
    : HeaderSkipBySizeMatcher(system, romsDictionary)
{
    public override int MultipleSize => 8192;
}