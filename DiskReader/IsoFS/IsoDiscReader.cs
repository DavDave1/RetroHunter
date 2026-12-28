namespace DiskReader.IsoFS;

public sealed class IsoDiscReader : IDiscReader
{
    public const int SectorSize = 2048;

    private readonly string _filePath;
    private readonly FileStream _stream;
    private readonly DiscTrack[] _tracks;
    private bool _disposed;

    public IsoDiscReader(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        _filePath = filePath;
        _stream = File.OpenRead(filePath);

        var byteLength = _stream.Length;
        _tracks =
        [
            new DiscTrack
            {
                TrackNumber = 1,
                SessionNumber = 1,
                Mode = TrackMode.Mode1,
                StartLba = 0,
                FrameCount = (uint)(byteLength / SectorSize),
                ByteLength = byteLength,
                SectorSize = SectorSize,
                SectorHeaderSize = 0,
                UserDataSize = SectorSize
            }
        ];
    }

    public IReadOnlyList<DiscTrack> Tracks => _tracks;

    public bool ReadSector(int trackIndex, uint relativeLba, Span<byte> buffer)
    {
        if (_disposed || trackIndex != 0 || buffer.Length > SectorSize)
            return false;

        if (buffer.IsEmpty)
            return true;

        var fileOffset = (long)relativeLba * SectorSize;
        if (fileOffset < 0 || _stream.Length - fileOffset < buffer.Length)
            return false;

        return ReadExactAt(fileOffset, buffer);
    }

    public bool ReadData(int trackIndex, uint relativeLba, Span<byte> buffer)
    {
        if (_disposed || trackIndex != 0)
            return false;

        if (buffer.IsEmpty)
            return true;

        var fileOffset = (long)relativeLba * SectorSize;
        if (fileOffset < 0 || _stream.Length - fileOffset < buffer.Length)
            return false;

        return ReadExactAt(fileOffset, buffer);
    }

    public List<string> GetAllTrackFiles()
    {
        return [_filePath];
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _stream.Dispose();
    }

    private bool ReadExactAt(long fileOffset, Span<byte> destination)
    {
        var totalRead = 0;
        while (totalRead < destination.Length)
        {
            var read = RandomAccess.Read(_stream.SafeFileHandle, destination[totalRead..], fileOffset + totalRead);
            if (read == 0)
                return false;

            totalRead += read;
        }

        return true;
    }
}