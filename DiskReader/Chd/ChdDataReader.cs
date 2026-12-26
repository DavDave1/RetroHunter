using DiskReader.BinCue;

namespace DiskReader.Chd;

public class ChdDataReader : IDiskDatakReader
{
    private readonly string _chdFileName;
    private readonly byte[] _hunkBuffer = [];

    private readonly uint _hunkSize;

    private readonly DiskImage.ReadMode _readMode;
    private readonly uint _sectorsPerHunk;
    private readonly List<Track> _tracks = [];

    private readonly SafeChdHandle _chd;
    private int _currentHunk = -1;
    private uint _currentHunkOffset;
    private uint _currentLba;
    private uint _trackFileOffset;

    private int _trackIndex;

    public ChdDataReader(string filePath, DiskImage.ReadMode readMode)
    {
        _chdFileName = filePath;
        _readMode = readMode;

        var result = LibChdAccess.Open(filePath, ChdConstants.CHD_OPEN_READ, IntPtr.Zero, out _chd);

        if (result != 0 || _chd.IsInvalid)
        {
            _chd.Dispose();
            throw new FileLoadException($"Chd reader failed to open file with error {result}", filePath);
        }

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

    public bool Seek(uint lba)
    {
        var disc_frame = lba;
        var hunk_index = disc_frame / _sectorsPerHunk;

        _currentHunkOffset = disc_frame % _sectorsPerHunk * ChdConstants.CHD_CD_SECTOR_DATA_SIZE;
        _currentLba = lba;

        if (_currentHunk != hunk_index)
        {
            var result = LibChdAccess.ReadHunk(_chd, hunk_index, _hunkBuffer);
            if (result != 0) return false;

            _currentHunk = (int)hunk_index;
        }

        return true;
    }

    public bool SeekRelative(uint lba)
    {
        return Seek(lba + _trackFileOffset);
    }

    public bool Read(byte[] buffer)
    {
        var readLen = 0;
        var nextLba = _currentLba;
        while (readLen < buffer.Length)
        {
            var sizeToRead = Math.Min(2048, buffer.Length - readLen);

            var hunkStart = (int)_currentHunkOffset + _tracks[_trackIndex].SectorHeaderSize;

            _hunkBuffer.AsSpan(hunkStart, sizeToRead).CopyTo(buffer.AsSpan(readLen));

            readLen += sizeToRead;
            nextLba++;
            if (readLen < buffer.Length && !Seek(nextLba)) return false;
        }

        return true;
    }

    public List<string> GetAllTrackFiles()
    {
        return [_chdFileName];
    }

    public void Dispose()
    {
        _chd.Dispose();
        GC.SuppressFinalize(this);
    }

    public bool OpenFirstTrack(uint session = 1)
    {
        _trackIndex = 0;
        _trackFileOffset = 0;

        foreach (var track in _tracks)
        {
            if ((_readMode == DiskImage.ReadMode.TreatAudioTracksAsData || track.TrackType != Track.ETrackType.Audio) &&
                track.SessionNr == session)
                break;

            _trackIndex++;
            _trackFileOffset += (uint)track.TrackSize;
        }

        return _trackIndex >= 0 && _trackIndex < _tracks.Count;
    }

    public bool OpenNextTrack(uint session = 1)
    {
        do
        {
            _trackIndex++;
            _trackFileOffset += (uint)_tracks[_trackIndex - 1].TrackSize;

            if ((_readMode == DiskImage.ReadMode.TreatAudioTracksAsData ||
                 _tracks[_trackIndex].TrackType != Track.ETrackType.Audio) &&
                _tracks[_trackIndex].SessionNr == session)
                return true;
        } while (_trackIndex < _tracks.Count);

        return false;
    }

    private void ParseTrackList()
    {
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
