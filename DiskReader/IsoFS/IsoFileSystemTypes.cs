using System.Text;

namespace DiskReader.IsoFS;

public static class Constants
{
    public const int DESCRIPTORS_START_ADDR = 0x10;
    public const int PRIMARY_VOLUME_ID = 0x01;
    public static readonly byte[] STANDARD_ID = [0x43, 0x44, 0x30, 0x30, 0x31]; // CD001 

    public static int Int32LsbMsbToInt(ReadOnlySpan<byte> buffer)
    {
        return BitConverter.IsLittleEndian
            ? BitConverter.ToInt32(buffer[..4])
            : BitConverter.ToInt32(buffer[4..8]);
    }

    public static int Int16LsbMsbToInt(ReadOnlySpan<byte> buffer)
    {
        return BitConverter.IsLittleEndian
            ? BitConverter.ToInt16(buffer[..2])
            : BitConverter.ToInt16(buffer[2..4]);
    }
}

public class VolumeDescriptor
{
    public string Identifier = "";
    public byte Type;
    public byte Version;
}

public class PrimaryVolume : VolumeDescriptor
{
    public int LogicalBlockSize;
    public int OptPathTableBELbaLocation;
    public int OptPathTableLocation;
    public int PathTableBELbaLocation;
    public int PathTableLocation;
    public int PathTableSize;
    public DirectoryRecord RootDirectory;
    public string SystemIdentifier = "";
    public string VolumeIdentifier = "";
    public int VolumeSequenceNumber;
    public int VolumeSetSize;
    public int VolumeSpaceSize;

    public PrimaryVolume(ReadOnlySpan<byte> buffer)
    {
        Type = buffer[0];
        Identifier = Encoding.UTF8.GetString(buffer[1..6]);
        Version = buffer[6];
        SystemIdentifier = Encoding.UTF8.GetString(buffer[8..40]).TrimEnd();
        VolumeIdentifier = Encoding.UTF8.GetString(buffer[40..72]).TrimEnd();
        VolumeSpaceSize = Constants.Int32LsbMsbToInt(buffer[80..88]);
        VolumeSetSize = Constants.Int16LsbMsbToInt(buffer[120..124]);
        VolumeSequenceNumber = Constants.Int16LsbMsbToInt(buffer[124..128]);
        LogicalBlockSize = Constants.Int16LsbMsbToInt(buffer[128..132]);
        PathTableSize = Constants.Int32LsbMsbToInt(buffer[132..140]);
        PathTableLocation = BitConverter.IsLittleEndian
            ? BitConverter.ToInt32(buffer[140..144])
            : BitConverter.ToInt32(buffer[144..148]);
        OptPathTableLocation = BitConverter.IsLittleEndian
            ? BitConverter.ToInt32(buffer[148..152])
            : BitConverter.ToInt32(buffer[152..156]);
        RootDirectory = new DirectoryRecord(buffer[156..190]);
    }
}

public class DirectoryRecord
{
    public int DataLength;
    public byte ExtendedAttributeRecordLength;
    public string FileName;
    public byte FileNameLength;
    public byte InterleaveGapSize;
    public byte InterleavedFileUnitSize;
    public uint Location;
    public byte RecordLength;
    public int VolumeSequenceNumber;

    public DirectoryRecord(ReadOnlySpan<byte> buffer)
    {
        RecordLength = buffer[0];
        ExtendedAttributeRecordLength = buffer[1];
        Location = (uint)Constants.Int32LsbMsbToInt(buffer[2..10]);
        DataLength = Constants.Int32LsbMsbToInt(buffer[10..18]);
        // TODO: parse date and time
        InterleavedFileUnitSize = buffer[26];
        InterleaveGapSize = buffer[27];
        VolumeSequenceNumber = Constants.Int16LsbMsbToInt(buffer[28..32]);
        FileNameLength = buffer[32];

        var fileNameBufferEnd = 33 + FileNameLength;
        FileName = Encoding.UTF8.GetString(buffer[33..fileNameBufferEnd]).Replace(";1", "");
    }
}