using DiskReader.BinCue;
using DiskReader.Chd;
using DiskReader.IsoFS;

namespace DiskReader;

public sealed class DiscReaderFactory : IDiscReaderFactory
{
    public static DiscReaderFactory Default { get; } = new();

    public IDiscReader Create(string filePath, DiscReadMode readMode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var extension = Path.GetExtension(filePath);

        if (string.Equals(extension, ".cue", StringComparison.OrdinalIgnoreCase))
            return new BinCueDataReader(filePath, readMode);

        if (string.Equals(extension, ".chd", StringComparison.OrdinalIgnoreCase))
            return new ChdDataReader(filePath, readMode);

        if (string.Equals(extension, ".iso", StringComparison.OrdinalIgnoreCase))
            return new IsoDiscReader(filePath);

        throw new UnsupportedFormatException($"Extension '{extension}' is not supported by DiscReader.");
    }
}