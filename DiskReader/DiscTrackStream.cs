namespace DiskReader;

public sealed class DiscTrackStream : Stream
{
    private readonly IDiscReader _reader;
    private readonly int _trackIndex;
    private readonly DiscTrack _track;
    private readonly int _userDataSize;
    private readonly long _length;
    private readonly byte[] _sectorBuffer;

    private long _position;
    private long _cachedLba = -1;

    public DiscTrackStream(IDiscReader reader, int trackIndex)
    {
        ArgumentNullException.ThrowIfNull(reader);

        if ((uint)trackIndex >= (uint)reader.Tracks.Count)
            throw new ArgumentOutOfRangeException(nameof(trackIndex), trackIndex, "Track index is out of range.");

        _reader = reader;
        _trackIndex = trackIndex;
        _track = reader.Tracks[trackIndex];
        _userDataSize = _track.UserDataSize;

        if (_userDataSize <= 0)
            throw new ArgumentException($"Track {trackIndex} has non-positive user data size ({_userDataSize}).",
                nameof(trackIndex));

        _length = (long)_track.FrameCount * _userDataSize;
        _sectorBuffer = new byte[_userDataSize];
    }

    public int TrackIndex => _trackIndex;

    public DiscTrack Track => _track;

    public override bool CanRead => true;

    public override bool CanSeek => true;

    public override bool CanWrite => false;

    public override long Length => _length;

    public override long Position
    {
        get => _position;
        set
        {
            if (value < 0)
                throw new ArgumentOutOfRangeException(nameof(value), "Stream position cannot be negative.");

            _position = value;
        }
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        ValidateBufferArguments(buffer, offset, count);
        return Read(buffer.AsSpan(offset, count));
    }

    public override int Read(Span<byte> buffer)
    {
        if (buffer.IsEmpty || _position >= _length)
            return 0;

        var remaining = (int)Math.Min(buffer.Length, _length - _position);
        var totalRead = 0;

        while (totalRead < remaining)
        {
            var lba = (uint)(_position / _userDataSize);
            var offsetInSector = (int)(_position % _userDataSize);

            if (_cachedLba != lba)
            {
                if (!_reader.ReadData(_trackIndex, lba, _sectorBuffer))
                {
                    _cachedLba = -1;
                    break;
                }

                _cachedLba = lba;
            }

            var toCopy = Math.Min(_userDataSize - offsetInSector, remaining - totalRead);
            _sectorBuffer.AsSpan(offsetInSector, toCopy).CopyTo(buffer.Slice(totalRead, toCopy));
            _position += toCopy;
            totalRead += toCopy;
        }

        return totalRead;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        var target = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            SeekOrigin.End => _length + offset,
            _ => throw new ArgumentOutOfRangeException(nameof(origin), origin, "Unsupported seek origin.")
        };

        if (target < 0)
            throw new IOException("Attempted to seek before the beginning of the stream.");

        _position = target;
        return _position;
    }

    public override void Flush()
    {
    }

    public override void SetLength(long value)
    {
        throw new NotSupportedException();
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        throw new NotSupportedException();
    }
}