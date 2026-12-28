using System.Diagnostics.CodeAnalysis;

namespace DiskReader.IsoFS;

public class RawIsoFileSystemProvider : IFileSystem
{
    private readonly IDiscReader _reader;
    private PrimaryVolume _primaryVolumeInfo;

    public RawIsoFileSystemProvider(IDiscReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        _reader = reader;

        if (!reader.OpenFirstTrack() || !TryReadPrimaryVolumeInfo(reader, out var primaryVolumeInfo))
            throw new UnsupportedFormatException("No primary volume info found.");

        _primaryVolumeInfo = primaryVolumeInfo;
    }

    private RawIsoFileSystemProvider(IDiscReader reader, PrimaryVolume primaryVolumeInfo)
    {
        _reader = reader;
        _primaryVolumeInfo = primaryVolumeInfo;
    }

    public static RawIsoFileSystemProvider? TryCreate(IDiscReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        if (!reader.OpenFirstTrack())
            return null;

        return TryReadPrimaryVolumeInfo(reader, out var primaryVolumeInfo)
            ? new RawIsoFileSystemProvider(reader, primaryVolumeInfo)
            : null;
    }

    public byte[]? ReadFile(string filename)
    {
        if (string.IsNullOrEmpty(filename)) return null;

        var record = GetDirectory(filename);
        if (record == null) return null;

        if (!_reader.Seek(record.Location)) return null;

        var buffer = new byte[record.DataLength];
        return _reader.Read(buffer) ? buffer : null;
    }

    public byte[] GetVolumeHeader()
    {
        _reader.OpenFirstTrack();
        _reader.SeekRelative(0);

        var volHeader = new byte[IsoDiscReader.SectorSize];
        _reader.Read(volHeader);

        return volHeader;
    }

    private DirectoryRecord? GetDirectory(string filename)
    {
        var pathParts = filename.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (pathParts.Length == 0) return null;

        if (!_reader.OpenFirstTrack()) return null;

        if (TryReadPrimaryVolumeInfo(_reader, out var primaryVolumeInfo))
        {
            _primaryVolumeInfo = primaryVolumeInfo;

            var currentDir = FindInCurrentVolume(pathParts);
            if (currentDir != null) return currentDir;
        }

        while (_reader.OpenNextTrack())
        {
            if (!TryReadPrimaryVolumeInfo(_reader, out primaryVolumeInfo))
                continue;

            _primaryVolumeInfo = primaryVolumeInfo;

            var currentDir = FindInCurrentVolume(pathParts);
            if (currentDir != null) return currentDir;
        }

        return null;
    }

    private DirectoryRecord? FindInCurrentVolume(string[] pathParts)
    {
        DirectoryRecord? currentDir = _primaryVolumeInfo.RootDirectory;

        foreach (var dir in pathParts)
        {
            if (currentDir == null) return null;
            currentDir = GetChild(currentDir, dir);
        }

        return currentDir;
    }

    public List<DirectoryRecord> GetChildren(DirectoryRecord parent)
    {
        List<DirectoryRecord> children = [];
        if (!_reader.Seek(parent.Location)) return children;

        var data = new byte[parent.DataLength];
        if (!_reader.Read(data)) return children;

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

    public DirectoryRecord? GetChild(DirectoryRecord parent, string childName)
    {
        if (!_reader.Seek(parent.Location)) return null;

        var data = new byte[parent.DataLength];
        if (!_reader.Read(data)) return null;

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

    private static bool TryReadPrimaryVolumeInfo(IDiscReader reader, [NotNullWhen(true)] out PrimaryVolume? primaryVolume)
    {
        primaryVolume = null;

        if (!reader.SeekRelative(Constants.DESCRIPTORS_START_ADDR))
            return false;

        var volumeInfoData = new byte[IsoDiscReader.SectorSize];
        if (!reader.Read(volumeInfoData))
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