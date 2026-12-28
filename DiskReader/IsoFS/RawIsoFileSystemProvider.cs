using DiskReader.Chd;

namespace DiskReader.IsoFS;

public class RawIsoFileSystemProvider : IFileSystemProvider
{
    private readonly IDiskDatakReader _reader;
    private PrimaryVolume? _primaryVolumeInfo;
    private bool _pvdValid;

    public RawIsoFileSystemProvider(string filePath, DiskImage.ReadMode readMode)
    {
        var extension = Path.GetExtension(filePath).ToLowerInvariant();

        _reader = extension switch
        {
            ".cue" => new BinCueDataReader(filePath, readMode),
            ".chd" => new ChdDataReader(filePath, readMode),
            _ => throw new NotSupportedException($"Extension {extension} is not supported by OperaFSReader")
        };

        try
        {
            ReadPrimaryVolumeInfo();
        }
        catch
        {
            _reader.Dispose();
            throw;
        }
    }

    public List<string> GetAllTrackFiles()
    {
        return _reader?.GetAllTrackFiles() ?? [];
    }

    public byte[]? ReadFile(string filename)
    {
        var record = GetDirectory(filename);

        if (record == null) return null;

        if (!_reader.Seek(record.Location)) return null;


        var buffer = new byte[record.DataLength];

        if (!_reader.Read(buffer)) return null;

        return buffer;
    }

    public byte[] GetVolumeHeader()
    {
        _reader.SeekRelative(0);

        var volHeader = new byte[2048];
        _reader.Read(volHeader);

        return volHeader;
    }

    public bool ReadDataRaw(byte[] buffer, uint sector, uint track, uint session = 1)
    {
        _pvdValid = false;
        _reader.OpenFirstTrack(session);

        var currTrack = 0;
        while (currTrack < track)
            if (_reader.OpenNextTrack(session))
                currTrack++;
            else
                return false;

        return _reader.SeekRelative(sector) && _reader.Read(buffer);
    }

    public void Dispose()
    {
        _reader.Dispose();
    }

    private DirectoryRecord? GetDirectory(string filename)
    {
        if (!_pvdValid)
        {
            _reader.OpenFirstTrack();
            ReadPrimaryVolumeInfo();
        }

        var pathParts = filename.Split('/');

        var currentDir = FindInCurrentVolume(pathParts);
        if (currentDir != null) return currentDir;

        while (_reader.OpenNextTrack())
        {
            ReadPrimaryVolumeInfo();

            currentDir = FindInCurrentVolume(pathParts);
            if (currentDir != null) return currentDir;
        }

        return null;
    }

    private DirectoryRecord? FindInCurrentVolume(string[] pathParts)
    {
        var currentDir = _primaryVolumeInfo?.RootDirectory;

        foreach (var dir in pathParts)
            if (currentDir != null)
                currentDir = GetChild(currentDir, dir);

        return currentDir;
    }

    public List<DirectoryRecord> GetChildren(DirectoryRecord parent)
    {
        _reader.Seek(parent.Location);

        var data = new byte[parent.DataLength];

        _reader.Read(data);

        var dataOffset = 0;
        List<DirectoryRecord> children = [];
        while (dataOffset < data.Length)
        {
            var record = new DirectoryRecord(data.AsSpan(dataOffset));

            if (record.RecordLength == 0) break;

            children.Add(record);

            dataOffset += record.RecordLength;
        }

        return children;
    }

    public DirectoryRecord? GetChild(DirectoryRecord parent, string childName)
    {
        _reader.Seek(parent.Location);

        var data = new byte[parent.DataLength];

        _reader.Read(data);

        var dataOffset = 0;
        while (dataOffset < data.Length)
        {
            var record = new DirectoryRecord(data.AsSpan(dataOffset));

            if (record.FileName == childName) return record;

            if (record.RecordLength == 0) break;

            dataOffset += record.RecordLength;
        }

        return null;
    }

    private void ReadPrimaryVolumeInfo()
    {
        uint volumeInfoBlock = Constants.DESCRIPTORS_START_ADDR;

        var volumeInfoData = new byte[2048];

        _reader.SeekRelative(volumeInfoBlock);
        _reader.Read(volumeInfoData);

        if (volumeInfoData[0] == Constants.PRIMARY_VOLUME_ID &&
            volumeInfoData.AsSpan(1, 5).SequenceEqual(Constants.STANDARD_ID))
        {
            _primaryVolumeInfo = new PrimaryVolume(volumeInfoData);
            _pvdValid = true;
        }
        else
            throw new UnsupportedFormatException("No primary volume info found");
    }
}