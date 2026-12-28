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

    private static readonly Func<IDiscReader, IFileSystem?>[] DefaultFileSystemProbers =
    [
        RawIsoFileSystemProvider.TryCreate,
        OperaFileSystemProvider.TryCreate
    ];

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
            _fileSystem = ProbeFileSystem(_reader, DefaultFileSystemProbers);
        }
        catch
        {
            _reader.Dispose();
            throw;
        }
    }

    public DiskImage(IDiscReader reader)
        : this(reader, DefaultFileSystemProbers)
    {
    }

    public DiskImage(IDiscReader reader, IEnumerable<Func<IDiscReader, IFileSystem?>> fileSystemProbers)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(fileSystemProbers);

        _reader = reader;
        try
        {
            _fileSystem = ProbeFileSystem(_reader, fileSystemProbers);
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

        try
        {
            (_fileSystem as IDisposable)?.Dispose();
        }
        finally
        {
            _reader.Dispose();
        }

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

        var volHeader = new byte[IsoDiscReader.SectorSize];
        if (TryFindTrackIndex(trackOffset: 0, session: 1, out var trackIndex))
            _reader.ReadData(trackIndex, 0, volHeader);

        return volHeader;
    }

    public bool ReadDataRaw(byte[] buffer, uint sector, uint track, uint session = 1)
    {
        ArgumentNullException.ThrowIfNull(buffer);

        if (!TryFindTrackIndex(track, session, out var trackIndex))
            return false;

        return _reader.ReadData(trackIndex, sector, buffer);
    }

    private bool TryFindTrackIndex(uint trackOffset, uint session, out int trackIndex)
    {
        uint matched = 0;
        for (var i = 0; i < _reader.Tracks.Count; i++)
        {
            if (_reader.Tracks[i].SessionNumber != session)
                continue;

            if (matched == trackOffset)
            {
                trackIndex = i;
                return true;
            }

            matched++;
        }

        trackIndex = -1;
        return false;
    }

    private static IFileSystem? ProbeFileSystem(
        IDiscReader reader,
        IEnumerable<Func<IDiscReader, IFileSystem?>> fileSystemProbers)
    {
        foreach (var prober in fileSystemProbers)
        {
            ArgumentNullException.ThrowIfNull(prober);

            var fileSystem = prober(reader);
            if (fileSystem != null)
                return fileSystem;
        }

        return null;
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