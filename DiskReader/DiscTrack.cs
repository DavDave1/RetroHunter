namespace DiskReader;

public sealed class DiscTrack
{
    public int TrackNumber { get; init; }

    public uint SessionNumber { get; init; } = 1;

    public TrackMode Mode { get; init; }

    public uint StartLba { get; init; }

    public uint FrameCount { get; init; }

    public long ByteLength { get; init; }

    public int SectorSize { get; init; }

    public int SectorHeaderSize { get; init; }

    public int UserDataSize { get; init; }

    public static int GetSectorHeaderSize(TrackMode mode)
    {
        return mode switch
        {
            TrackMode.Mode1 or TrackMode.Mode1Raw => 16,
            TrackMode.Mode2 or TrackMode.Mode2Raw or TrackMode.Mode2Form1 or TrackMode.Mode2Form2
                or TrackMode.Mode2FormMix => 24,
            TrackMode.Audio => 0,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unsupported track mode.")
        };
    }

    public static int GetSectorHeaderSize(TrackMode mode, int sectorSize)
    {
        return mode == TrackMode.Mode1 && sectorSize == 2048 ? 0 : GetSectorHeaderSize(mode);
    }

    public static int GetUserDataSize(TrackMode mode, int sectorSize)
    {
        return mode switch
        {
            TrackMode.Audio => sectorSize,
            TrackMode.Mode2Form2 => 2324,
            TrackMode.Mode1 or TrackMode.Mode1Raw or TrackMode.Mode2 or TrackMode.Mode2Raw
                or TrackMode.Mode2Form1 or TrackMode.Mode2FormMix => 2048,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unsupported track mode.")
        };
    }
}