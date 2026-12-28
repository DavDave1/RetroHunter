using Microsoft.Win32.SafeHandles;

namespace DiskReader.BinCue;

internal sealed class BinCueDataReader : IDiscReader
{
    private readonly Cue _cue;
    private readonly List<Stream> _streams = [];
    private readonly List<TrackEntry> _entries = [];
    private readonly List<DiscTrack> _tracks = [];
    private bool _disposed;

    public BinCueDataReader(string filePath, DiscReadMode readMode)
        : this(new Cue(filePath, readMode), readMode, File.OpenRead)
    {
    }

    internal BinCueDataReader(Cue cue, DiscReadMode readMode, Func<string, Stream> openTrackStream)
    {
        ArgumentNullException.ThrowIfNull(cue);
        ArgumentNullException.ThrowIfNull(openTrackStream);

        _cue = cue;

        try
        {
            var cueFilePath = _cue.GetAllFiles()[0];
            var cueDirectory = Path.GetDirectoryName(cueFilePath) ?? string.Empty;
            var openSources = new Dictionary<string, StreamSource>(StringComparer.Ordinal);

            foreach (var cueTrack in _cue.Tracks)
            {
                if (readMode == DiscReadMode.SkipAudioTracks && cueTrack.TrackType == TrackMode.Audio)
                    continue;

                var fullPath = Path.Combine(cueDirectory, cueTrack.FilePath);
                if (!openSources.TryGetValue(fullPath, out var source))
                {
                    var stream = openTrackStream(fullPath);
                    _streams.Add(stream);
                    source = stream is FileStream fileStream
                        ? new StreamSource(fileStream.SafeFileHandle, Stream: null, SyncRoot: null)
                        : new StreamSource(FileHandle: null, stream, new Lock());
                    openSources[fullPath] = source;
                }

                var discTrack = cueTrack.ToDiscTrack(cueTrack.FileSectorOffset);
                _entries.Add(new TrackEntry(discTrack, cueTrack, source));
                _tracks.Add(discTrack);
            }

            if (_entries.Count == 0)
                throw new UnsupportedFormatException($"{cueFilePath} is not a valid cue file");
        }
        catch
        {
            DisposeStreams();
            throw;
        }
    }

    public IReadOnlyList<DiscTrack> Tracks => _tracks;

    public List<string> GetAllTrackFiles()
    {
        return _cue.GetAllFiles();
    }

    public bool ReadSector(int trackIndex, uint relativeLba, Span<byte> buffer)
    {
        if (_disposed || (uint)trackIndex >= (uint)_entries.Count)
            return false;

        var entry = _entries[trackIndex];
        var track = entry.DiscTrack;
        if (track.SectorSize <= 0 || buffer.Length > track.SectorSize)
            return false;

        if (buffer.IsEmpty)
            return true;

        var lbaInTrack = (long)relativeLba + entry.CueTrack.PregapSectors;
        var fileOffset = lbaInTrack * track.SectorSize;
        if (fileOffset < 0 || track.ByteLength - fileOffset < buffer.Length)
            return false;

        return ReadExactAt(entry.Source, fileOffset, buffer);
    }

    public bool ReadData(int trackIndex, uint relativeLba, Span<byte> buffer)
    {
        if (_disposed || (uint)trackIndex >= (uint)_entries.Count)
            return false;

        var entry = _entries[trackIndex];
        var track = entry.DiscTrack;
        var userDataSize = track.UserDataSize;
        if (track.SectorSize <= 0 || userDataSize <= 0)
            return false;

        if (buffer.IsEmpty)
            return true;

        var pregap = entry.CueTrack.PregapSectors;
        if (track.SectorHeaderSize == 0 && userDataSize == track.SectorSize)
        {
            var contiguousOffset = ((long)relativeLba + pregap) * track.SectorSize;
            if (contiguousOffset < 0 || track.ByteLength - contiguousOffset < buffer.Length)
                return false;

            return ReadExactAt(entry.Source, contiguousOffset, buffer);
        }

        var written = 0;
        long sectorOffset = 0;
        while (written < buffer.Length)
        {
            var lbaInTrack = (long)relativeLba + pregap + sectorOffset;
            var fileOffset = lbaInTrack * track.SectorSize + track.SectorHeaderSize;
            var toRead = Math.Min(userDataSize, buffer.Length - written);

            if (fileOffset < 0 || track.ByteLength - fileOffset < toRead)
                return false;

            if (!ReadExactAt(entry.Source, fileOffset, buffer.Slice(written, toRead)))
                return false;

            written += toRead;
            sectorOffset++;
        }

        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        DisposeStreams();
        GC.SuppressFinalize(this);
    }

    private void DisposeStreams()
    {
        foreach (var stream in _streams)
            stream.Dispose();

        _streams.Clear();
    }

    private static bool ReadExactAt(StreamSource source, long fileOffset, Span<byte> destination)
    {
        if (source.FileHandle != null)
        {
            var totalRead = 0;
            while (totalRead < destination.Length)
            {
                var read = RandomAccess.Read(source.FileHandle, destination[totalRead..], fileOffset + totalRead);
                if (read == 0)
                    return false;

                totalRead += read;
            }

            return true;
        }

        lock (source.SyncRoot!)
        {
            var stream = source.Stream!;
            if (fileOffset < 0 || stream.Length - fileOffset < destination.Length)
                return false;

            stream.Seek(fileOffset, SeekOrigin.Begin);
            var totalRead = 0;
            while (totalRead < destination.Length)
            {
                var read = stream.Read(destination[totalRead..]);
                if (read == 0)
                    return false;

                totalRead += read;
            }

            return true;
        }
    }

    private readonly record struct StreamSource(SafeFileHandle? FileHandle, Stream? Stream, Lock? SyncRoot);

    private readonly record struct TrackEntry(DiscTrack DiscTrack, Track CueTrack, StreamSource Source);
}