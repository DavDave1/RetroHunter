using DiskReader.IsoFS;
using DiskReader.OperaFS;

namespace DiskReader;

public class DiskImage : IDisposable
{
    public enum ReadMode
    {
        SkipAudioTracks,
        TreatAudioTracksAsData
    }

    private readonly IDiscReader _reader;
    private readonly IFileSystem? _fileSystem;
    private bool _disposed;

    public DiskImage(string filePath, ReadMode readMode = ReadMode.SkipAudioTracks)
        : this(filePath, ToDiscReadMode(readMode), DiscReaderFactory.Default)
    {
    }

    public DiskImage(string filePath, DiscReadMode readMode)
        : this(filePath, readMode, DiscReaderFactory.Default)
    {
    }

    public DiskImage(string filePath, DiscReadMode readMode, IDiscReaderFactory readerFactory)
    {
        ArgumentNullException.ThrowIfNull(readerFactory);

        _reader = readerFactory.Create(filePath, readMode);
        try
        {
            _fileSystem = ProbeFileSystem(_reader);
        }
        catch
        {
            _reader.Dispose();
            throw;
        }
    }

    public DiskImage(IDiscReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        _reader = reader;
        try
        {
            _fileSystem = ProbeFileSystem(_reader);
        }
        catch
        {
            _reader.Dispose();
            throw;
        }
    }

    public bool HasFileSystem => _fileSystem != null;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _reader.Dispose();
        GC.SuppressFinalize(this);
    }

    public List<string> GetAllTrackFiles()
    {
        return _reader.GetAllTrackFiles();
    }

    public bool TryReadFile(string filename, out byte[]? data)
    {
        if (_fileSystem == null)
        {
            data = null;
            return false;
        }

        data = _fileSystem.ReadFile(filename);
        return data != null;
    }

    public byte[]? ReadFile(string filename)
    {
        return TryReadFile(filename, out var data) ? data : null;
    }

    public byte[] GetVolumeHeader()
    {
        if (_fileSystem != null)
            return _fileSystem.GetVolumeHeader();

        _reader.OpenFirstTrack();
        _reader.SeekRelative(0);

        var volHeader = new byte[2048];
        _reader.Read(volHeader);
        return volHeader;
    }

    public bool ReadDataRaw(byte[] buffer, uint sector, uint track, uint session = 1)
    {
        if (!_reader.OpenFirstTrack(session))
            return false;

        uint currTrack = 0;
        while (currTrack < track)
        {
            if (_reader.OpenNextTrack(session))
                currTrack++;
            else
                return false;
        }

        return _reader.SeekRelative(sector) && _reader.Read(buffer);
    }

    private static IFileSystem? ProbeFileSystem(IDiscReader reader)
    {
        return (IFileSystem?)RawIsoFileSystemProvider.TryCreate(reader)
               ?? OperaFileSystemProvider.TryCreate(reader);
    }

    private static DiscReadMode ToDiscReadMode(ReadMode readMode)
    {
        return readMode switch
        {
            ReadMode.SkipAudioTracks => DiscReadMode.SkipAudioTracks,
            ReadMode.TreatAudioTracksAsData => DiscReadMode.TreatAudioTracksAsData,
            _ => throw new ArgumentOutOfRangeException(nameof(readMode), readMode, "Unsupported read mode.")
        };
    }
}