namespace DiskReader.BinCue;

public class Cue
{
    private static readonly Dictionary<LineType, string> LINE_START = new()
    {
        { LineType.File, "FILE" },
        { LineType.Track, "TRACK" },
        { LineType.Index, "INDEX" },
        { LineType.Catalog, "CATALOG" },
        { LineType.Comment, "REM" },
        { LineType.Flags, "FLAGS" }
    };

    private readonly FileInfo _cueFile;
    private readonly DiskImage.ReadMode _readMode;

    private int _trackIndex;

    public Cue(string filePath, DiskImage.ReadMode readMode)
    {
        _cueFile = new FileInfo(filePath);
        _readMode = readMode;

        using var cueStream = _cueFile.OpenRead();
        using TextReader reader = new StreamReader(cueStream);

        var currLineType = LineType.File;
        var lineNr = 0;
        uint sessionNr = 1;

        while (true)
        {
            var rawLine = reader.ReadLine();
            lineNr++;

            if (rawLine == null) break;

            var line = rawLine.Trim();
            if (line.Length == 0) continue;

            // ignore
            if (line.StartsWith(LINE_START[LineType.Catalog]) || line.StartsWith(LINE_START[LineType.Flags])) continue;

            // End of previous file, begin new
            if (currLineType == LineType.Index && !line.StartsWith(LINE_START[LineType.Index]))
                currLineType = LineType.File;

            if (line.StartsWith(LINE_START[LineType.Comment]))
            {
                var comment = line[LINE_START[LineType.Comment].Length..].Trim();

                if (comment.StartsWith("SESSION"))
                {
                    var sessionParts = comment.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                    if (sessionParts.Length >= 2)
                        sessionNr = uint.Parse(sessionParts[1]);
                }

                continue;
            }

            if (!line.StartsWith(LINE_START[currLineType]))
                throw new DiskReaderException($"Unexpected tag at line {lineNr}");

            if (currLineType == LineType.File)
            {
                // High density area starts at sector 45000.
                // See https://github.com/flyinghead/flycast/blob/e1da1c3a55ad09545d2eefbd8b909689602a4de7/core/imgread/cue.cpp#L123
                // TOOD: investigate why and possibly find a generic implementation for this.
                Tracks.Add(new Track
                {
                    FilePath = ParseFileName(line, lineNr),
                    SessionNr = sessionNr
                });

                currLineType = LineType.Track;
            }
            else if (currLineType == LineType.Track)
            {
                var lineSplit = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                Tracks.Last().TrackNr = int.Parse(lineSplit[1]);

                if (lineSplit[2] == "AUDIO")
                {
                    Tracks.Last().TrackType = Track.ETrackType.Audio;
                    Tracks.Last().SectorSize = 2352;
                }
                else if (lineSplit[2].StartsWith("MODE2"))
                {
                    Tracks.Last().TrackType = Track.ETrackType.Mode2;
                    Tracks.Last().SectorSize = int.Parse(lineSplit[2].Split('/').Skip(1).First());
                }
                else if (lineSplit[2].StartsWith("MODE1"))
                {
                    Tracks.Last().TrackType = Track.ETrackType.Mode1;
                    Tracks.Last().SectorSize = int.Parse(lineSplit[2].Split('/').Skip(1).First());
                }
                else
                {
                    throw new DiskReaderException($"Unknown track type on line {lineNr}");
                }

                currLineType = LineType.Index;
            }
            else if (currLineType == LineType.Index)
            {
                var lineSplit = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                var indexNr = uint.Parse(lineSplit[1]);

                var timeSplit = lineSplit[2].Split(':');

                var index = new Track.TrackIndex
                {
                    nr = indexNr,
                    mm = uint.Parse(timeSplit[0]),
                    ss = uint.Parse(timeSplit[1]),
                    ff = uint.Parse(timeSplit[2])
                };

                Tracks.Last().Indices.Add(index);
            }
        }

        foreach (var track in Tracks) track.TrackSize = GetBinLength(track.FilePath);

        foreach (var track in Tracks)
        {
            if (track.SectorHeaderSize == 0) continue;

            using var trackFile = new FileInfo(GetBinAbsolutePath(track.FilePath)).OpenRead();

            var volumeHeaderSector = 16 + track.PregapSectors;
            trackFile.Seek(volumeHeaderSector * track.SectorSize, SeekOrigin.Begin);

            var sectorHeader = new byte[track.SectorHeaderSize];

            trackFile.ReadExactly(sectorHeader);

            var minutes = (uint)((sectorHeader[12] >> 4) * 10 + (sectorHeader[12] & 0x0F));
            var seconds = (uint)((sectorHeader[13] >> 4) * 10 + (sectorHeader[13] & 0x0F));
            var frames = (uint)((sectorHeader[14] >> 4) * 10 + (sectorHeader[14] & 0x0F));

            track.FileSectorOffset = (minutes * 60 + seconds) * 75 + frames - 150 - 16;
        }
    }

    public List<Track> Tracks { get; } = [];

    public bool SelectFirstTrack(uint session)
    {
        _trackIndex = Tracks
            .FindIndex(t => t.SessionNr == session && (_readMode == DiskImage.ReadMode.TreatAudioTracksAsData ||
                                                       t.TrackType != Track.ETrackType.Audio));

        return _trackIndex >= 0;
    }

    public bool SelectNextTrack(uint session)
    {
        _trackIndex++;

        while (_trackIndex < Tracks.Count)
        {
            if (Tracks[_trackIndex].SessionNr == session &&
                (_readMode == DiskImage.ReadMode.TreatAudioTracksAsData ||
                 Tracks[_trackIndex].TrackType != Track.ETrackType.Audio))
                break;

            _trackIndex++;
        }

        return _trackIndex < Tracks.Count;
    }

    public Stream OpenTrack()
    {
        return new FileInfo(GetBinAbsolutePath(Tracks[_trackIndex].FilePath)).OpenRead();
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

    private long GetBinLength(string fileName)
    {
        return new FileInfo(GetBinAbsolutePath(fileName)).Length;
    }

    private static string ParseFileName(string line, int lineNr)
    {
        var afterTag = line[LINE_START[LineType.File].Length..].TrimStart();
        if (afterTag.Length == 0)
            throw new DiskReaderException($"Missing file name at line {lineNr}");

        if (afterTag[0] == '"')
        {
            var closingQuote = afterTag.IndexOf('"', 1);
            if (closingQuote <= 1)
                throw new DiskReaderException($"Invalid quoted file name at line {lineNr}");

            return afterTag[1..closingQuote];
        }

        var parts = afterTag.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return parts[0];
    }

    private string GetBinAbsolutePath(string fileName)
    {
        return Path.Combine(_cueFile.DirectoryName ?? string.Empty, fileName);
    }

    private enum LineType
    {
        File,
        Track,
        Index,
        Catalog,
        Comment,
        Flags
    }
}
