namespace DiskReader.BinCue;

internal static class CueSheetParser
{
    private static readonly Dictionary<LineType, string> LineStart = new()
    {
        { LineType.File, "FILE" },
        { LineType.Track, "TRACK" },
        { LineType.Index, "INDEX" },
        { LineType.Catalog, "CATALOG" },
        { LineType.Comment, "REM" },
        { LineType.Flags, "FLAGS" }
    };

    public static List<Track> Parse(TextReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        List<Track> tracks = [];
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

            if (line.StartsWith(LineStart[LineType.Catalog], StringComparison.Ordinal) ||
                line.StartsWith(LineStart[LineType.Flags], StringComparison.Ordinal))
                continue;

            // End of previous file, begin new
            if (currLineType == LineType.Index && !line.StartsWith(LineStart[LineType.Index], StringComparison.Ordinal))
                currLineType = LineType.File;

            if (line.StartsWith(LineStart[LineType.Comment], StringComparison.Ordinal))
            {
                var comment = line[LineStart[LineType.Comment].Length..].Trim();

                if (comment.StartsWith("SESSION", StringComparison.Ordinal))
                {
                    var sessionParts = comment.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                    if (sessionParts.Length >= 2)
                    {
                        if (!uint.TryParse(sessionParts[1], out sessionNr))
                            throw new DiskReaderException($"Invalid session number at line {lineNr}");
                    }
                }

                continue;
            }

            if (!line.StartsWith(LineStart[currLineType], StringComparison.Ordinal))
                throw new DiskReaderException($"Unexpected tag at line {lineNr}");

            if (currLineType == LineType.File)
            {
                tracks.Add(new Track
                {
                    FilePath = ParseFileName(line, lineNr),
                    SessionNr = sessionNr
                });

                currLineType = LineType.Track;
            }
            else if (currLineType == LineType.Track)
            {
                var lineSplit = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (lineSplit.Length < 3 || !int.TryParse(lineSplit[1], out var trackNr))
                    throw new DiskReaderException($"Malformed TRACK directive at line {lineNr}");

                var currentTrack = tracks[^1];
                currentTrack.TrackNr = trackNr;

                var typeToken = lineSplit[2];
                if (typeToken == "AUDIO")
                {
                    currentTrack.TrackType = TrackMode.Audio;
                    currentTrack.SectorSize = 2352;
                }
                else if (typeToken.StartsWith("MODE2", StringComparison.Ordinal))
                {
                    currentTrack.TrackType = TrackMode.Mode2;
                    currentTrack.SectorSize = ParseSectorSize(typeToken, lineNr);
                }
                else if (typeToken.StartsWith("MODE1", StringComparison.Ordinal))
                {
                    currentTrack.TrackType = TrackMode.Mode1;
                    currentTrack.SectorSize = ParseSectorSize(typeToken, lineNr);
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
                if (lineSplit.Length < 3 || !uint.TryParse(lineSplit[1], out var indexNr))
                    throw new DiskReaderException($"Malformed INDEX directive at line {lineNr}");

                var timeSplit = lineSplit[2].Split(':');
                if (timeSplit.Length != 3 ||
                    !uint.TryParse(timeSplit[0], out var mm) ||
                    !uint.TryParse(timeSplit[1], out var ss) ||
                    !uint.TryParse(timeSplit[2], out var ff))
                    throw new DiskReaderException($"Malformed INDEX timestamp at line {lineNr}");

                tracks[^1].Indices.Add(new Track.TrackIndex
                {
                    nr = indexNr,
                    mm = mm,
                    ss = ss,
                    ff = ff
                });
            }
        }

        return tracks;
    }

    public static uint ReadBcdSectorOffset(Stream trackStream, Track track)
    {
        ArgumentNullException.ThrowIfNull(trackStream);
        ArgumentNullException.ThrowIfNull(track);

        if (track.SectorHeaderSize == 0)
            return 0;

        var volumeHeaderSector = 16L + track.PregapSectors;
        trackStream.Seek(volumeHeaderSector * track.SectorSize, SeekOrigin.Begin);

        var sectorHeader = new byte[track.SectorHeaderSize];
        trackStream.ReadExactly(sectorHeader);

        var minutes = DecodeBcd(sectorHeader[12]);
        var seconds = DecodeBcd(sectorHeader[13]);
        var frames = DecodeBcd(sectorHeader[14]);

        return (minutes * 60 + seconds) * 75 + frames - 150 - 16;
    }

    private static uint DecodeBcd(byte value)
    {
        return (uint)((value >> 4) * 10 + (value & 0x0F));
    }

    private static int ParseSectorSize(string typeToken, int lineNr)
    {
        var parts = typeToken.Split('/');
        if (parts.Length < 2 || !int.TryParse(parts[1], out var sectorSize) || sectorSize <= 0)
            throw new DiskReaderException($"Invalid sector size on line {lineNr}");

        return sectorSize;
    }

    private static string ParseFileName(string line, int lineNr)
    {
        var afterTag = line[LineStart[LineType.File].Length..].TrimStart();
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
