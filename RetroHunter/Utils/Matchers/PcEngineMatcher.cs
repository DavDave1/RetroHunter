using System.Collections.Generic;
using RetroHunter.Models;

namespace RetroHunter.Utils.Matchers;

public class PcEngineMatcher(GameSystem system, Dictionary<string, Rom> romsDictionary, MatcherCache? cache = null)
    : HeaderSkipBySizeMatcher(system, romsDictionary, cache)
{
    public override int MultipleSize => 131072;
}