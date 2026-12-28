using System.Collections.Generic;
using RetroHunter.Models;

namespace RetroHunter.Utils.Matchers;

public class Atari7800Matcher(GameSystem system, Dictionary<string, Rom> romsDictionary, MatcherCache? cache = null)
    : HeaderSkipByTagMatcher(system, romsDictionary, cache)
{
    // \1ATARI7800
    private static readonly byte[] HEADER_TAG = [0x01, 0x41, 0x54, 0x41, 0x52, 0x49, 0x37, 0x38, 0x30, 0x30];
    public override int SkipSize => 128 - HEADER_TAG.Length;

    public override List<byte[]> HeaderTags => [HEADER_TAG];
}