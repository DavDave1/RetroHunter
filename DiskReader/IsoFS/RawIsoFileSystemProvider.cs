using System.Diagnostics.CodeAnalysis;

namespace DiskReader.IsoFS;

public class RawIsoFileSystemProvider : IFileSystem
{
    private readonly IDiscReader _reader;
    private readonly int _primaryTrackIndex;

    public RawIsoFileSystemProvider(IDiscReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        _reader = reader;

        if (!TryFindPrimaryVolume(reader, out var primaryTrackIndex, out _))
            throw new UnsupportedFormatException("No primary volume info found.");

        _primaryTrackIndex = primaryTrackIndex;
    }

    private RawIsoFileSystemProvider(IDiscReader reader, int primaryTrackIndex)
    {
        _reader = reader;
        _primaryTrackIndex = primaryTrackIndex;
    }

    public static RawIsoFileSystemProvider? TryCreate(IDiscReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        return TryFindPrimaryVolume(reader, out var primaryTrackIndex, out _)
            ? new RawIsoFileSystemProvider(reader, primaryTrackIndex)
            : null;
    }

    public byte[]? ReadFile(string filename)
    {
        if (string.IsNullOrEmpty(filename)) return null;

        if (!TryFindFile(filename, out var trackIndex, out var record))
            return null;

        if (!TryGetRelativeLba(_reader.Tracks[trackIndex], record.Location, out var relativeLba))
            return null;

        var buffer = new byte[record.DataLength];
        return _reader.ReadData(trackIndex, relativeLba, buffer) ? buffer : null;
    }

    public byte[] GetVolumeHeader()
    {
        var volHeader = new byte[IsoDiscReader.SectorSize];
        _reader.ReadData(_primaryTrackIndex, 0, volHeader);
        return volHeader;
    }

    public List<DirectoryRecord> GetChildren(DirectoryRecord parent)
    {
        return GetChildren(_primaryTrackIndex, parent);
    }

    public DirectoryRecord? GetChild(DirectoryRecord parent, string childName)
    {
        return GetChild(_primaryTrackIndex, parent, childName);
    }

    private bool TryFindFile(string filename, out int foundTrackIndex, [NotNullWhen(true)] out DirectoryRecord? foundRecord)
    {
        foundTrackIndex = -1;
        foundRecord = null;

        var pathParts = filename.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (pathParts.Length == 0) return false;

        for (var i = 0; i < _reader.Tracks.Count; i++)
        {
            var track = _reader.Tracks[i];
            if (track.SessionNumber != 1 || track.Mode == TrackMode.Audio)
                continue;

            if (!TryReadPrimaryVolumeInfo(_reader, i, out var primaryVolumeInfo))
                continue;

            var currentDir = FindInCurrentVolume(i, primaryVolumeInfo, pathParts);
            if (currentDir != null)
            {
                foundTrackIndex = i;
                foundRecord = currentDir;
                return true;
            }
        }

        return false;
    }

    private DirectoryRecord? FindInCurrentVolume(int trackIndex, PrimaryVolume primaryVolumeInfo, string[] pathParts)
    {
        DirectoryRecord? currentDir = primaryVolumeInfo.RootDirectory;

        foreach (var dir in pathParts)
        {
            if (currentDir == null) return null;
            currentDir = GetChild(trackIndex, currentDir, dir);
        }

        return currentDir;
    }

    private List<DirectoryRecord> GetChildren(int trackIndex, DirectoryRecord parent)
    {
        List<DirectoryRecord> children = [];
        if (!TryGetRelativeLba(_reader.Tracks[trackIndex], parent.Location, out var relativeLba))
            return children;

        var data = new byte[parent.DataLength];
        if (!_reader.ReadData(trackIndex, relativeLba, data))
            return children;

        var dataOffset = 0;
        while (dataOffset < data.Length)
        {
            var recordLength = data[dataOffset];
            if (recordLength == 0)
            {
                var nextSectorOffset = (dataOffset / IsoDiscReader.SectorSize + 1) * IsoDiscReader.SectorSize;
                if (nextSectorOffset >= data.Length) break;
                dataOffset = nextSectorOffset;
                continue;
            }

            if (dataOffset + recordLength > data.Length) break;

            var record = new DirectoryRecord(data.AsSpan(dataOffset, recordLength));
            children.Add(record);

            dataOffset += record.RecordLength;
        }

        return children;
    }

    private DirectoryRecord? GetChild(int trackIndex, DirectoryRecord parent, string childName)
    {
        if (!TryGetRelativeLba(_reader.Tracks[trackIndex], parent.Location, out var relativeLba))
            return null;

        var data = new byte[parent.DataLength];
        if (!_reader.ReadData(trackIndex, relativeLba, data))
            return null;

        var dataOffset = 0;
        while (dataOffset < data.Length)
        {
            var recordLength = data[dataOffset];
            if (recordLength == 0)
            {
                var nextSectorOffset = (dataOffset / IsoDiscReader.SectorSize + 1) * IsoDiscReader.SectorSize;
                if (nextSectorOffset >= data.Length) break;
                dataOffset = nextSectorOffset;
                continue;
            }

            if (dataOffset + recordLength > data.Length) break;

            var record = new DirectoryRecord(data.AsSpan(dataOffset, recordLength));
            if (record.FileName == childName) return record;

            dataOffset += record.RecordLength;
        }

        return null;
    }

    private static bool TryGetRelativeLba(DiscTrack track, uint absoluteLba, out uint relativeLba)
    {
        if (absoluteLba < track.StartLba)
        {
            relativeLba = 0;
            return false;
        }

        relativeLba = absoluteLba - track.StartLba;
        return true;
    }

    private static bool TryFindPrimaryVolume(
        IDiscReader reader,
        out int trackIndex,
        [NotNullWhen(true)] out PrimaryVolume? primaryVolume)
    {
        for (var i = 0; i < reader.Tracks.Count; i++)
        {
            var track = reader.Tracks[i];
            if (track.SessionNumber != 1 || track.Mode == TrackMode.Audio)
                continue;

            if (TryReadPrimaryVolumeInfo(reader, i, out primaryVolume))
            {
                trackIndex = i;
                return true;
            }
        }

        trackIndex = -1;
        primaryVolume = null;
        return false;
    }

    private static bool TryReadPrimaryVolumeInfo(
        IDiscReader reader,
        int trackIndex,
        [NotNullWhen(true)] out PrimaryVolume? primaryVolume)
    {
        primaryVolume = null;

        var volumeInfoData = new byte[IsoDiscReader.SectorSize];
        if (!reader.ReadData(trackIndex, Constants.DESCRIPTORS_START_ADDR, volumeInfoData))
            return false;

        if (volumeInfoData[0] == Constants.PRIMARY_VOLUME_ID &&
            volumeInfoData.AsSpan(1, 5).SequenceEqual(Constants.STANDARD_ID))
        {
            primaryVolume = new PrimaryVolume(volumeInfoData);
            return true;
        }

        return false;
    }
}