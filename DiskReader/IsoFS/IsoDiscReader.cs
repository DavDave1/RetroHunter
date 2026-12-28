namespace DiskReader.IsoFS;

public sealed class IsoDiscReader : IDiscReader
{
    public const int SectorSize = 2048;

    private readonly string _filePath;
    private readonly FileStream _stream;
    private bool _disposed;

    public IsoDiscReader(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        _filePath = filePath;
        _stream = File.OpenRead(filePath);
    }

    public bool Seek(uint lba)
    {
        if (_disposed) return false;

        var position = (long)lba * SectorSize;
        if (position < 0 || position > _stream.Length) return false;

        _stream.Seek(position, SeekOrigin.Begin);
        return true;
    }

    public bool SeekRelative(uint lba)
    {
        return Seek(lba);
    }

    public bool Read(byte[] buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);

        if (_disposed) return false;
        if (buffer.Length == 0) return true;
        if (_stream.Length - _stream.Position < buffer.Length) return false;

        _stream.ReadExactly(buffer);
        return true;
    }

    public List<string> GetAllTrackFiles()
    {
        return [_filePath];
    }

    public bool OpenFirstTrack(uint session = 1)
    {
        return !_disposed && session == 1 && Seek(0);
    }

    public bool OpenNextTrack(uint session = 1)
    {
        return false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _stream.Dispose();
    }
}