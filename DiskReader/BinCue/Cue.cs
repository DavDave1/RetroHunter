namespace DiskReader.BinCue;

public class Cue
{
    private readonly FileInfo _cueFile;
    private readonly DiscReadMode _readMode;
    private readonly Func<string, Stream> _openTrackStream;

    private int _trackIndex;

    public Cue(string filePath, DiscReadMode readMode)
    {
        _cueFile = new FileInfo(filePath);
        _readMode = readMode;
        _openTrackStream = static path => new FileInfo(path).OpenRead();

        using var cueStream = _cueFile.OpenRead();
        using TextReader reader = new StreamReader(cueStream);
        InitializeTracks(reader, _openTrackStream);
    }

    internal Cue(TextReader cueReader, string cueFilePath, DiscReadMode readMode, Func<string, Stream> openTrackStream)
    {
        ArgumentNullException.ThrowIfNull(cueReader);
        ArgumentException.ThrowIfNullOrWhiteSpace(cueFilePath);
        ArgumentNullException.ThrowIfNull(openTrackStream);

        _cueFile = new FileInfo(cueFilePath);
        _readMode = readMode;
        _openTrackStream = openTrackStream;

        InitializeTracks(cueReader, _openTrackStream);
    }

    public List<Track> Tracks { get; } = [];

    public bool SelectFirstTrack(uint session)
    {
        _trackIndex = Tracks
            .FindIndex(t => t.SessionNr == session && (_readMode == DiscReadMode.TreatAudioTracksAsData ||
                                                       t.TrackType != TrackMode.Audio));

        return _trackIndex >= 0;
    }

    public bool SelectNextTrack(uint session)
    {
        _trackIndex++;

        while (_trackIndex < Tracks.Count)
        {
            if (Tracks[_trackIndex].SessionNr == session &&
                (_readMode == DiscReadMode.TreatAudioTracksAsData ||
                 Tracks[_trackIndex].TrackType != TrackMode.Audio))
                break;

            _trackIndex++;
        }

        return _trackIndex < Tracks.Count;
    }

    public Stream OpenTrack()
    {
        return _openTrackStream(GetBinAbsolutePath(Tracks[_trackIndex].FilePath));
    }

    public Track CurrentTrack()
    {
        return Tracks[_trackIndex];
    }

    public FileStream? GetBin(string fileName)
    {
        return new FileInfo(GetBinAbsolutePath(fileName)).OpenRead();
    }

    public List<string> GetAllFiles()
    {
        return [_cueFile.FullName, .. Tracks.Select(t => GetBinAbsolutePath(t.FilePath))];
    }

    private void InitializeTracks(TextReader cueReader, Func<string, Stream> openTrackStream)
    {
        Tracks.AddRange(CueSheetParser.Parse(cueReader));

        foreach (var track in Tracks)
        {
            using var trackStream = openTrackStream(GetBinAbsolutePath(track.FilePath));
            track.TrackSize = trackStream.Length;

            if (track.SectorHeaderSize != 0)
                track.FileSectorOffset = CueSheetParser.ReadBcdSectorOffset(trackStream, track);
        }
    }

    private string GetBinAbsolutePath(string fileName)
    {
        return Path.Combine(_cueFile.DirectoryName ?? string.Empty, fileName);
    }
}