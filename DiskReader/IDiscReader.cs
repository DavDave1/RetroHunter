namespace DiskReader;

public interface IDiscReader : IDisposable
{
    IReadOnlyList<DiscTrack> Tracks { get; }

    bool ReadSector(int trackIndex, uint relativeLba, Span<byte> buffer);

    bool ReadData(int trackIndex, uint relativeLba, Span<byte> buffer);

    List<string> GetAllTrackFiles();
}