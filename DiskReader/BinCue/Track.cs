namespace DiskReader.BinCue;

public class Track
{
    public string FilePath { get; set; } = "";

    public int TrackNr { get; set; }

    public int SectorSize { get; set; }

    public long TrackSize { get; set; }

    public uint SessionNr { get; set; }

    public uint PregapSectors => (uint)Indices.Sum(i => i.SectorsOffset);

    public uint FileSectorOffset { get; set; }

    public int SectorHeaderSize => DiscTrack.GetSectorHeaderSize(TrackType, SectorSize);

    public int UserDataSize => DiscTrack.GetUserDataSize(TrackType, SectorSize);

    public TrackMode TrackType { get; set; }

    public List<TrackIndex> Indices { get; set; } = [];

    public DiscTrack ToDiscTrack(uint startLba)
    {
        var frameCount = SectorSize > 0 ? (uint)(TrackSize / SectorSize) : 0u;
        var usableFrames = frameCount > PregapSectors ? frameCount - PregapSectors : 0u;

        return new DiscTrack
        {
            TrackNumber = TrackNr,
            SessionNumber = SessionNr,
            Mode = TrackType,
            StartLba = startLba,
            FrameCount = usableFrames,
            ByteLength = TrackSize,
            SectorSize = SectorSize,
            SectorHeaderSize = SectorHeaderSize,
            UserDataSize = UserDataSize
        };
    }

    public class TrackIndex
    {
        public uint ff;
        public uint mm;
        public uint nr;
        public uint ss;

        public uint SectorsOffset => (mm * 60 + ss) * 75 + ff;
    }
}