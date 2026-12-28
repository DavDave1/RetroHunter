namespace DiskReader.Chd;

internal static class ChdMetadataParser
{
    public static DiscTrack ParseTrackMetadata(string metadata, uint startLba = 0)
    {
        if (metadata == null)
            throw new DiskReaderException("CHD track metadata is null.");

        var nulIndex = metadata.IndexOf('\0');
        var trimmed = (nulIndex >= 0 ? metadata[..nulIndex] : metadata).Trim();
        if (trimmed.Length == 0)
            throw new DiskReaderException("CHD track metadata is empty.");

        var tokens = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        int? trackNumber = null;
        string? typeString = null;
        uint? frameCount = null;

        foreach (var token in tokens)
        {
            if (token.StartsWith("TRACK:", StringComparison.Ordinal))
            {
                var value = token["TRACK:".Length..];
                if (!int.TryParse(value, out var parsedTrack))
                    throw new DiskReaderException($"Invalid CHD track number '{value}' in metadata '{trimmed}'.");

                trackNumber = parsedTrack;
            }
            else if (token.StartsWith("TYPE:", StringComparison.Ordinal))
            {
                typeString = token["TYPE:".Length..];
            }
            else if (token.StartsWith("FRAMES:", StringComparison.Ordinal))
            {
                var value = token["FRAMES:".Length..];
                if (!uint.TryParse(value, out var parsedFrames))
                    throw new DiskReaderException($"Invalid CHD frame count '{value}' in metadata '{trimmed}'.");

                frameCount = parsedFrames;
            }
        }

        if (trackNumber == null || string.IsNullOrEmpty(typeString) || frameCount == null)
            throw new DiskReaderException($"Malformed CHD track metadata '{trimmed}'.");

        var mode = ParseTrackMode(typeString);
        const int sectorSize = ChdConstants.CHD_CD_SECTOR_DATA_SIZE;

        return new DiscTrack
        {
            TrackNumber = trackNumber.Value,
            SessionNumber = 1,
            Mode = mode,
            StartLba = startLba,
            FrameCount = frameCount.Value,
            ByteLength = (long)frameCount.Value * sectorSize,
            SectorSize = sectorSize,
            SectorHeaderSize = DiscTrack.GetSectorHeaderSize(mode, sectorSize),
            UserDataSize = mode == TrackMode.Audio ? 2352 : DiscTrack.GetUserDataSize(mode, sectorSize)
        };
    }

    public static TrackMode ParseTrackMode(string type)
    {
        return type switch
        {
            "MODE1_RAW" => TrackMode.Mode1Raw,
            "MODE1" => TrackMode.Mode1,
            "MODE2" => TrackMode.Mode2,
            "MODE2_RAW" => TrackMode.Mode2Raw,
            "MODE2_FORM1" => TrackMode.Mode2Form1,
            "MODE2_FORM2" => TrackMode.Mode2Form2,
            "MODE2_FORM_MIX" => TrackMode.Mode2FormMix,
            "AUDIO" => TrackMode.Audio,
            _ => throw new UnsupportedFormatException($"Unknown track type '{type}'.")
        };
    }

    public static DiscTrack CreateDvdTrack(uint hunkBytes, uint totalHunks)
    {
        var sectorSize = (int)hunkBytes;
        return new DiscTrack
        {
            TrackNumber = 0,
            SessionNumber = 1,
            Mode = TrackMode.Mode1,
            StartLba = 0,
            FrameCount = totalHunks,
            ByteLength = (long)hunkBytes * totalHunks,
            SectorSize = sectorSize,
            SectorHeaderSize = 0,
            UserDataSize = DiscTrack.GetUserDataSize(TrackMode.Mode1, sectorSize)
        };
    }
}
