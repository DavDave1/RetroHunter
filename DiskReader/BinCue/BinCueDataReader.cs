using DiskReader.BinCue;

namespace DiskReader;

internal class BinCueDataReader : IDiscReader
{
    private readonly Cue _cue;
    private uint _currentLba;

    private long _currentPosition = -1;
    private uint _positionInSector;

    private Stream? _track;
    private bool _disposed;

    public BinCueDataReader(string filePath, DiscReadMode readMode)
    {
        _cue = new Cue(filePath, readMode);

        try
        {
            if (!OpenFirstTrack())
                throw new UnsupportedFormatException($"{filePath} is not a valid cue file");
        }
        catch
        {
            _track?.Dispose();
            _track = null;
            throw;
        }
    }

    public List<string> GetAllTrackFiles()
    {
        return _cue.GetAllFiles();
    }

    public bool Seek(uint lba)
    {
        if (_disposed || _track == null) return false;

        var lbaInTrack = (long)lba + _cue.CurrentTrack().PregapSectors - _cue.CurrentTrack().FileSectorOffset;
        if (lbaInTrack < 0) return false;

        var position = lbaInTrack * _cue.CurrentTrack().SectorSize + _cue.CurrentTrack().SectorHeaderSize;

        if (_currentPosition == position && _positionInSector == 0) return true;

        if (position >= _cue.CurrentTrack().TrackSize) return OpenNextTrack() && Seek(lba);

        _currentLba = lba;
        _currentPosition = position;
        _positionInSector = 0;
        _track.Seek(_currentPosition, SeekOrigin.Begin);

        return true;
    }

    public bool SeekRelative(uint lba)
    {
        if (_disposed || _track == null) return false;

        return Seek(lba + _cue.CurrentTrack().FileSectorOffset);
    }

    public bool Read(byte[] buffer)
    {
        if (_disposed || _track == null) return false;

        var readLen = 0;
        var nextLba = _currentLba;
        while (readLen < buffer.Length)
        {
            var sizeToRead = (int)Math.Min(_cue.CurrentTrack().SectorRawSize - _positionInSector,
                buffer.Length - readLen);

            if (_track.Length - _track.Position < sizeToRead) return false;

            _track.ReadExactly(buffer, readLen, sizeToRead);
            readLen += sizeToRead;

            _positionInSector += (uint)sizeToRead;

            if (_positionInSector >= _cue.CurrentTrack().SectorRawSize)
            {
                ++nextLba;
                _positionInSector = 0;
            }

            if (readLen < buffer.Length && !Seek(nextLba)) return false;
        }

        return true;
    }

    public bool OpenFirstTrack(uint session = 1)
    {
        return !_disposed && _cue.SelectFirstTrack(session) && OpenTrack();
    }

    public bool OpenNextTrack(uint session = 1)
    {
        return !_disposed && _cue.SelectNextTrack(session) && OpenTrack();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _track?.Dispose();
        _track = null;
        GC.SuppressFinalize(this);
    }

    private bool OpenTrack()
    {
        _track?.Dispose();
        _track = _cue.OpenTrack();
        _currentPosition = -1;
        _positionInSector = 0;
        return SeekRelative(0);
    }
}