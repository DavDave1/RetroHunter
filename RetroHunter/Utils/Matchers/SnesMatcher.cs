using System.Collections.Generic;
using RetroHunter.Models;

namespace RetroHunter.Utils.Matchers;

public class SnesMatcher(GameSystem system, Dictionary<string, Rom> romsDictionary, MatcherCache? cache = null)
    : HeaderSkipBySizeMatcher(system, romsDictionary, cache)
{
    public override int MultipleSize => 8192;
}