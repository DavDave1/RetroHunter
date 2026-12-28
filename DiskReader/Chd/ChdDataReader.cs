using System.Runtime.CompilerServices;
using DiskReader.BinCue;

[assembly: InternalsVisibleTo("RetroHunter.Tests")]

namespace DiskReader.Chd;

public class ChdDataReader : IDiscReader
{
    private readonly string _chdFileName;
    private readonly byte[] _hunkBuffer = [];

    private readonly uint _hunkSize;

    private readonly DiscReadMode _readMode;
    private readonly uint _sectorsPerHunk;
    private readonly List<Track> _tracks = [];

    private readonly SafeChdHandle? _chd;
    private readonly Func<uint, byte[], bool> _readHunk;
    private int _currentHunk = -1;
    private uint _currentHunkOffset;
    private uint _currentLba;
    private uint _positionInSector;
    private uint _trackFileOffset;
    private bool _disposed;

    private int _trackIndex;

    public ChdDataReader(string filePath, DiscReadMode readMode)
    {
        _chdFileName = filePath;
        _readMode = readMode;

        var result = LibChdAccess.Open(filePath, ChdConstants.CHD_OPEN_READ, IntPtr.Zero, out _chd);

        if (result != 0 || _chd.IsInvalid)
        {
            _chd.Dispose();
            throw new DiskReaderException($"CHD reader failed to open '{filePath}' with error {result}.");
        }

        _readHunk = (hunkIndex, buffer) => LibChdAccess.ReadHunk(_chd, hunkIndex, buffer) == 0;

        try
        {
            _hunkSize = LibChdAccess.GetHunkSize(_chd);
            _sectorsPerHunk = _hunkSize / ChdConstants.CHD_CD_SECTOR_DATA_SIZE;
            _hunkBuffer = new byte[_hunkSize];

            ParseTrackList();
            OpenFirstTrack();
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
        IReadOnlyList<Track> tracks,
        Func<uint, byte[], bool> readHunk)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        ArgumentNullException.ThrowIfNull(readHunk);

        _chdFileName = fileName;
        _readMode = readMode;
        _hunkSize = hunkSize;
        _sectorsPerHunk = _hunkSize / ChdConstants.CHD_CD_SECTOR_DATA_SIZE;
        _hunkBuffer = new byte[_hunkSize];
        _tracks = [.. tracks];
        _readHunk = readHunk;

        OpenFirstTrack();
    }

    public bool Seek(uint lba)
    {
        var disc_frame = lba;
        var hunk_index = disc_frame / _sectorsPerHunk;

        if (_currentHunk != hunk_index)
        {
            if (!_readHunk(hunk_index, _hunkBuffer)) return false;

            _currentHunk = (int)hunk_index;
        }

        _currentHunkOffset = disc_frame % _sectorsPerHunk * ChdConstants.CHD_CD_SECTOR_DATA_SIZE;
        _currentLba = lba;
        _positionInSector = 0;

        return true;
    }

    public bool SeekRelative(uint lba)
    {
        return Seek(lba + _trackFileOffset);
    }

    public bool Read(byte[] buffer)
    {
        if (_tracks.Count == 0 || _trackIndex < 0 || _trackIndex >= _tracks.Count) return false;

        var track = _tracks[_trackIndex];
        var sectorRawSize = track.SectorRawSize;
        if (sectorRawSize <= 0) return false;

        var sectorHeaderSize = track.SectorHeaderSize;
        var readLen = 0;
        var nextLba = _currentLba;
        while (readLen < buffer.Length)
        {
            if (_positionInSector >= sectorRawSize)
            {
                nextLba++;
                if (!Seek(nextLba)) return false;
            }

            var sizeToRead = Math.Min(sectorRawSize - (int)_positionInSector, buffer.Length - readLen);
            var hunkStart = (int)_currentHunkOffset + sectorHeaderSize + (int)_positionInSector;

            _hunkBuffer.AsSpan(hunkStart, sizeToRead).CopyTo(buffer.AsSpan(readLen));

            readLen += sizeToRead;
            _positionInSector += (uint)sizeToRead;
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

    public bool OpenFirstTrack(uint session = 1)
    {
        _trackIndex = 0;
        _trackFileOffset = 0;

        foreach (var track in _tracks)
        {
            if ((_readMode == DiscReadMode.TreatAudioTracksAsData || track.TrackType != Track.ETrackType.Audio) &&
                track.SessionNr == session)
                break;

            _trackIndex++;
            _trackFileOffset += (uint)track.TrackSize;
        }

        return _trackIndex >= 0 && _trackIndex < _tracks.Count;
    }

    public bool OpenNextTrack(uint session = 1)
    {
        while (_trackIndex < _tracks.Count)
        {
            if (_trackIndex >= 0)
                _trackFileOffset += (uint)_tracks[_trackIndex].TrackSize;

            _trackIndex++;
            if (_trackIndex >= _tracks.Count) return false;

            var track = _tracks[_trackIndex];
            if ((_readMode == DiscReadMode.TreatAudioTracksAsData || track.TrackType != Track.ETrackType.Audio) &&
                track.SessionNr == session)
                return true;
        }

        return false;
    }

    private void ParseTrackList()
    {
        if (_chd == null) return;

        uint trackIndex = 0;
        while (true)
        {
            var track = LibChdAccess.GetMetadata(_chd, trackIndex);
            if (track == null) break;

            _tracks.Add(track);

            trackIndex++;
        }
    }
}