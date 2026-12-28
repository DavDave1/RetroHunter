using Microsoft.Win32.SafeHandles;

namespace DiskReader.BinCue;

internal sealed class BinCueDataReader : IDiscReader
{
    private readonly Cue _cue;
    private readonly List<FileStream> _streams = [];
    private readonly List<TrackEntry> _entries = [];
    private readonly List<DiscTrack> _tracks = [];
    private bool _disposed;

    public BinCueDataReader(string filePath, DiscReadMode readMode)
    {
        _cue = new Cue(filePath, readMode);

        try
        {
            var cueDirectory = Path.GetDirectoryName(Path.GetFullPath(filePath)) ?? string.Empty;
            var openHandles = new Dictionary<string, SafeFileHandle>(StringComparer.Ordinal);

            foreach (var cueTrack in _cue.Tracks)
            {
                if (readMode == DiscReadMode.SkipAudioTracks && cueTrack.TrackType == TrackMode.Audio)
                    continue;

                var fullPath = Path.Combine(cueDirectory, cueTrack.FilePath);
                if (!openHandles.TryGetValue(fullPath, out var handle))
                {
                    var stream = File.OpenRead(fullPath);
                    _streams.Add(stream);
                    handle = stream.SafeFileHandle;
                    openHandles[fullPath] = handle;
                }

                var discTrack = cueTrack.ToDiscTrack(cueTrack.FileSectorOffset);
                _entries.Add(new TrackEntry(discTrack, cueTrack, handle));
                _tracks.Add(discTrack);
            }

            if (_entries.Count == 0)
                throw new UnsupportedFormatException($"{filePath} is not a valid cue file");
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

        return ReadExactAt(entry.FileHandle, fileOffset, buffer);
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

            return ReadExactAt(entry.FileHandle, contiguousOffset, buffer);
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

            if (!ReadExactAt(entry.FileHandle, fileOffset, buffer.Slice(written, toRead)))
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

    private static bool ReadExactAt(SafeFileHandle handle, long fileOffset, Span<byte> destination)
    {
        var totalRead = 0;
        while (totalRead < destination.Length)
        {
            var read = RandomAccess.Read(handle, destination[totalRead..], fileOffset + totalRead);
            if (read == 0)
                return false;

            totalRead += read;
        }

        return true;
    }

    private readonly record struct TrackEntry(DiscTrack DiscTrack, Track CueTrack, SafeFileHandle FileHandle);
}