using System;
using System.Collections.Concurrent;

namespace RetroHunter.Utils.Matchers;

public sealed class MatcherCache
{
    public ConcurrentDictionary<string, string> ArchiveInnerExtensions { get; } = new(StringComparer.Ordinal);

    public ConcurrentDictionary<string, string> Md5Hashes { get; } = new(StringComparer.Ordinal);

    public void Clear()
    {
        ArchiveInnerExtensions.Clear();
        Md5Hashes.Clear();
    }
}
