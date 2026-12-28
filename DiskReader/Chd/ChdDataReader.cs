using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("RetroHunter.Tests")]

namespace DiskReader.Chd;

public class ChdDataReader : IDiscReader
{
    private readonly string _chdFileName;
    private readonly byte[] _hunkBuffer = [];
    private readonly uint _hunkSize;
    private readonly DiscReadMode _readMode;
    private readonly uint _sectorsPerHunk;
    private readonly List<DiscTrack> _tracks = [];
    private readonly IChdHandle? _chd;
    private readonly IChdLibrary? _chdLibrary;
    private readonly Func<uint, byte[], bool> _readHunk;

    private int _currentHunk = -1;
    private bool _disposed;

    public ChdDataReader(string filePath, DiscReadMode readMode)
        : this(filePath, readMode, NativeChdLibrary.Instance)
    {
    }

    internal ChdDataReader(string filePath, DiscReadMode readMode, IChdLibrary chdLibrary)
    {
        ArgumentNullException.ThrowIfNull(chdLibrary);

        _chdFileName = filePath;
        _readMode = readMode;
        _chdLibrary = chdLibrary;

        var result = chdLibrary.Open(filePath, out _chd);

        if (result != 0 || _chd == null)
        {
            _chd?.Dispose();
            throw new DiskReaderException($"CHD reader failed to open '{filePath}' with error {result}.");
        }

        _readHunk = (hunkIndex, buffer) => chdLibrary.ReadHunk(_chd, hunkIndex, buffer);

        try
        {
            var header = chdLibrary.GetHeader(_chd);
            _hunkSize = header.hunkbytes;
            _sectorsPerHunk = _hunkSize / ChdConstants.CHD_CD_SECTOR_DATA_SIZE;
            _hunkBuffer = new byte[_hunkSize];

            ParseTrackList();
        }
        catch
        {
            _chd.Dispose();
            throw;
        }
    }

    internal ChdDataReader(
        string fileName,
        DiscReadMode readMode,
        uint hunkSize,
        IReadOnlyList<DiscTrack> tracks,
        Func<uint, byte[], bool> readHunk)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        ArgumentNullException.ThrowIfNull(readHunk);

        _chdFileName = fileName;
        _readMode = readMode;
        _hunkSize = hunkSize;
        _sectorsPerHunk = _hunkSize / ChdConstants.CHD_CD_SECTOR_DATA_SIZE;
        _hunkBuffer = new byte[_hunkSize];
        _readHunk = readHunk;

        foreach (var track in tracks)
        {
            if (_readMode == DiscReadMode.TreatAudioTracksAsData || track.Mode != TrackMode.Audio)
                _tracks.Add(track);
        }
    }

    public IReadOnlyList<DiscTrack> Tracks => _tracks;

    public bool ReadSector(int trackIndex, uint relativeLba, Span<byte> buffer)
    {
        if (_disposed || (uint)trackIndex >= (uint)_tracks.Count || _sectorsPerHunk == 0)
            return false;

        var track = _tracks[trackIndex];
        if (relativeLba >= track.FrameCount || buffer.Length > track.SectorSize)
            return false;

        if (buffer.IsEmpty)
            return true;

        var discFrame = track.StartLba + relativeLba;
        if (!EnsureHunkLoaded(discFrame, out var hunkOffset))
            return false;

        if (hunkOffset + buffer.Length > _hunkBuffer.Length)
            return false;

        _hunkBuffer.AsSpan(hunkOffset, buffer.Length).CopyTo(buffer);
        return true;
    }

    public bool ReadData(int trackIndex, uint relativeLba, Span<byte> buffer)
    {
        if (_disposed || (uint)trackIndex >= (uint)_tracks.Count || _sectorsPerHunk == 0)
            return false;

        var track = _tracks[trackIndex];
        var userDataSize = track.UserDataSize;
        if (userDataSize <= 0)
            return false;

        if (buffer.IsEmpty)
            return true;

        var written = 0;
        uint sectorOffset = 0;
        while (written < buffer.Length)
        {
            var currentRelativeLba = relativeLba + sectorOffset;
            if (currentRelativeLba >= track.FrameCount)
                return false;

            var discFrame = track.StartLba + currentRelativeLba;
            if (!EnsureHunkLoaded(discFrame, out var hunkOffset))
                return false;

            var toCopy = Math.Min(userDataSize, buffer.Length - written);
            var srcStart = hunkOffset + track.SectorHeaderSize;
            if (srcStart < 0 || srcStart + toCopy > _hunkBuffer.Length)
                return false;

            _hunkBuffer.AsSpan(srcStart, toCopy).CopyTo(buffer.Slice(written, toCopy));
            written += toCopy;
            sectorOffset++;
        }

        return true;
    }

    public List<string> GetAllTrackFiles()
    {
        return [_chdFileName];
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _chd?.Dispose();
        GC.SuppressFinalize(this);
    }

    private bool EnsureHunkLoaded(uint discFrame, out int hunkOffset)
    {
        var hunkIndex = discFrame / _sectorsPerHunk;
        if (_currentHunk != (int)hunkIndex)
        {
            if (!_readHunk(hunkIndex, _hunkBuffer))
            {
                hunkOffset = 0;
                return false;
            }

            _currentHunk = (int)hunkIndex;
        }

        hunkOffset = (int)(discFrame % _sectorsPerHunk * ChdConstants.CHD_CD_SECTOR_DATA_SIZE);
        return true;
    }

    private void ParseTrackList()
    {
        if (_chd == null || _chdLibrary == null) return;

        uint trackIndex = 0;
        uint nextStartLba = 0;
        while (true)
        {
            var track = ProbeTrack(_chdLibrary, _chd, trackIndex, nextStartLba);
            if (track == null) break;

            nextStartLba += track.FrameCount;

            if (_readMode == DiscReadMode.TreatAudioTracksAsData || track.Mode != TrackMode.Audio)
                _tracks.Add(track);

            trackIndex++;
        }
    }

    private static DiscTrack? ProbeTrack(IChdLibrary chdLibrary, IChdHandle handle, uint trackIndex, uint startLba)
    {
        if (chdLibrary.TryGetMetadata(handle, ChdConstants.CDROM_TRACK_METADATA2_TAG, trackIndex, out var metadata) ||
            chdLibrary.TryGetMetadata(handle, ChdConstants.CDROM_TRACK_METADATA_TAG, trackIndex, out metadata) ||
            chdLibrary.TryGetMetadata(handle, ChdConstants.GDROM_TRACK_METADATA_TAG, trackIndex, out metadata))
        {
            return ChdMetadataParser.ParseTrackMetadata(metadata, startLba);
        }

        if (chdLibrary.TryGetMetadata(handle, ChdConstants.DVD_METADATA_TAG, trackIndex, out _))
        {
            var header = chdLibrary.GetHeader(handle);
            return ChdMetadataParser.CreateDvdTrack(header.hunkbytes, header.totalhunks);
        }

        return null;
    }
}