using System.Diagnostics.CodeAnalysis;

namespace DiskReader.OperaFS;

public class OperaFileSystemProvider : IFileSystem
{
    private readonly IDiscReader _reader;
    private readonly VolumeHeaderInfo _volumeHeader;

    public OperaFileSystemProvider(IDiscReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        _reader = reader;

        if (!reader.OpenFirstTrack() || !TryReadVolumeHeader(reader, out var volumeHeader))
            throw new UnsupportedFormatException("Invalid OperaFS volume header identifier.");

        _volumeHeader = volumeHeader;
    }

    private OperaFileSystemProvider(IDiscReader reader, VolumeHeaderInfo volumeHeader)
    {
        _reader = reader;
        _volumeHeader = volumeHeader;
    }

    public static OperaFileSystemProvider? TryCreate(IDiscReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        if (!reader.OpenFirstTrack())
            return null;

        return TryReadVolumeHeader(reader, out var volumeHeader)
            ? new OperaFileSystemProvider(reader, volumeHeader)
            : null;
    }

    public byte[]? ReadFile(string filename)
    {
        if (string.IsNullOrEmpty(filename)) return null;

        var record = GetFile(filename);
        if (record == null) return null;

        if (!_reader.Seek(record.Offset)) return null;

        var buffer = new byte[record.ByteCount];
        return _reader.Read(buffer) ? buffer : null;
    }

    public byte[] GetVolumeHeader()
    {
        _reader.OpenFirstTrack();
        _reader.SeekRelative(0);

        var volHeader = new byte[VolumeHeaderInfo.HeaderSize];
        _reader.Read(volHeader);

        return volHeader;
    }

    private OperaFsEntry? GetFile(string filename)
    {
        var pathParts = filename.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (pathParts.Length == 0) return null;

        if (!_reader.Seek(_volumeHeader.RootDirectoryFirstCopyLocation))
            return null;

        var currentDir = new OperaFsDirectory(_reader, _volumeHeader.RootDirectoryFirstCopyLocation);

        OperaFsEntry? currentEntry = null;
        foreach (var dir in pathParts)
        {
            currentEntry = currentDir.Entries.FirstOrDefault(e => e.FileName == dir);

            if (currentEntry == null) break;

            if (currentEntry.IsDir()) currentDir = currentEntry.AsDirectory(_reader);
        }

        return currentEntry;
    }

    private static bool TryReadVolumeHeader(IDiscReader reader, [NotNullWhen(true)] out VolumeHeaderInfo? volumeHeader)
    {
        volumeHeader = null;

        if (!reader.SeekRelative(0))
            return false;

        var volHeader = new byte[VolumeHeaderInfo.HeaderSize];
        if (!reader.Read(volHeader))
            return false;

        return VolumeHeaderInfo.TryParse(volHeader, out volumeHeader);
    }
}