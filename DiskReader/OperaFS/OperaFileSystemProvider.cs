using System.Diagnostics.CodeAnalysis;

namespace DiskReader.OperaFS;

public class OperaFileSystemProvider : IFileSystem
{
    private readonly IDiscReader _reader;
    private readonly int _trackIndex;
    private readonly VolumeHeaderInfo _volumeHeader;

    public OperaFileSystemProvider(IDiscReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        _reader = reader;

        if (!TryFindOperaTrack(reader, out var trackIndex, out var volumeHeader))
            throw new UnsupportedFormatException("Invalid OperaFS volume header identifier.");

        _trackIndex = trackIndex;
        _volumeHeader = volumeHeader;
    }

    private OperaFileSystemProvider(IDiscReader reader, int trackIndex, VolumeHeaderInfo volumeHeader)
    {
        _reader = reader;
        _trackIndex = trackIndex;
        _volumeHeader = volumeHeader;
    }

    public static OperaFileSystemProvider? TryCreate(IDiscReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        return TryFindOperaTrack(reader, out var trackIndex, out var volumeHeader)
            ? new OperaFileSystemProvider(reader, trackIndex, volumeHeader)
            : null;
    }

    public byte[]? ReadFile(string filename)
    {
        if (string.IsNullOrEmpty(filename)) return null;

        var record = GetFile(filename);
        if (record == null) return null;

        var track = _reader.Tracks[_trackIndex];
        if (record.Offset < track.StartLba) return null;

        using var stream = new DiscTrackStream(_reader, _trackIndex);
        stream.Position = (long)(record.Offset - track.StartLba) * track.UserDataSize;

        var buffer = new byte[record.ByteCount];
        return TryReadExact(stream, buffer) ? buffer : null;
    }

    public byte[] GetVolumeHeader()
    {
        var volHeader = new byte[VolumeHeaderInfo.HeaderSize];
        _reader.ReadData(_trackIndex, 0, volHeader);
        return volHeader;
    }

    private OperaFsEntry? GetFile(string filename)
    {
        var pathParts = filename.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (pathParts.Length == 0) return null;

        using var stream = new DiscTrackStream(_reader, _trackIndex);
        var currentDir = ReadDirectory(stream, _reader.Tracks[_trackIndex], _volumeHeader.RootDirectoryFirstCopyLocation);
        if (currentDir == null) return null;

        OperaFsEntry? currentEntry = null;
        foreach (var dir in pathParts)
        {
            currentEntry = currentDir.Entries.FirstOrDefault(e => e.FileName == dir);
            if (currentEntry == null) break;

            if (currentEntry.IsDir())
            {
                currentDir = ReadDirectory(stream, _reader.Tracks[_trackIndex], currentEntry.Offset);
                if (currentDir == null) return null;
            }
        }

        return currentEntry;
    }

    private static OperaFsDirectory? ReadDirectory(DiscTrackStream stream, DiscTrack track, uint sector)
    {
        if (sector < track.StartLba) return null;

        stream.Position = (long)(sector - track.StartLba) * track.UserDataSize;

        Span<byte> headerBuffer = stackalloc byte[OperaFsDirectoryHeader.HeaderSize];
        if (!TryReadExact(stream, headerBuffer))
            return null;

        var header = new OperaFsDirectoryHeader(headerBuffer);
        List<OperaFsEntry> entries = [];
        Span<byte> entryBuffer = stackalloc byte[OperaFsEntry.EntrySize];

        while (true)
        {
            if (!TryReadExact(stream, entryBuffer))
                return null;

            var entry = new OperaFsEntry(entryBuffer);
            entries.Add(entry);

            if (entry.IsLastEntry())
                break;

            var skipBytes = (long)entry.CopiesCount * 4;
            if (skipBytes > 0)
            {
                if (stream.Position + skipBytes > stream.Length)
                    return null;

                stream.Seek(skipBytes, SeekOrigin.Current);
            }
        }

        return new OperaFsDirectory(header, entries);
    }

    private static bool TryReadExact(Stream stream, Span<byte> buffer)
    {
        var totalRead = 0;
        while (totalRead < buffer.Length)
        {
            var read = stream.Read(buffer[totalRead..]);
            if (read == 0)
                return false;

            totalRead += read;
        }

        return true;
    }

    private static bool TryFindOperaTrack(
        IDiscReader reader,
        out int trackIndex,
        [NotNullWhen(true)] out VolumeHeaderInfo? volumeHeader)
    {
        for (var i = 0; i < reader.Tracks.Count; i++)
        {
            var track = reader.Tracks[i];
            if (track.SessionNumber != 1 || track.Mode == TrackMode.Audio)
                continue;

            if (TryReadVolumeHeader(reader, i, out volumeHeader))
            {
                trackIndex = i;
                return true;
            }
        }

        trackIndex = -1;
        volumeHeader = null;
        return false;
    }

    private static bool TryReadVolumeHeader(
        IDiscReader reader,
        int trackIndex,
        [NotNullWhen(true)] out VolumeHeaderInfo? volumeHeader)
    {
        volumeHeader = null;

        var volHeader = new byte[VolumeHeaderInfo.HeaderSize];
        if (!reader.ReadData(trackIndex, 0, volHeader))
            return false;

        return VolumeHeaderInfo.TryParse(volHeader, out volumeHeader);
    }
}