using System.Buffers.Binary;
using System.Text;
using DiskReader.IsoFS;
using IsoConstants = DiskReader.IsoFS.Constants;

namespace RetroHunter.Tests.DiskReaderTests;

public class IsoFileSystemTypesTests
{
    private static void WriteBothEndianInt32(Span<byte> dest, int value)
    {
        BinaryPrimitives.WriteInt32LittleEndian(dest[..4], value);
        BinaryPrimitives.WriteInt32BigEndian(dest[4..8], value);
    }

    private static void WriteBothEndianInt16(Span<byte> dest, short value)
    {
        BinaryPrimitives.WriteInt16LittleEndian(dest[..2], value);
        BinaryPrimitives.WriteInt16BigEndian(dest[2..4], value);
    }

    [Fact]
    public void Constants_ValuesAndBothEndianHelpers_ReturnExpectedValues()
    {
        Assert.Equal(0x10, IsoConstants.DESCRIPTORS_START_ADDR);
        Assert.Equal(0x01, IsoConstants.PRIMARY_VOLUME_ID);
        Assert.Equal("CD001"u8.ToArray(), IsoConstants.STANDARD_ID);

        Span<byte> buf32 = stackalloc byte[8];
        WriteBothEndianInt32(buf32, 0x01020304);
        Assert.Equal(0x01020304, IsoConstants.Int32LsbMsbToInt(buf32));

        Span<byte> buf16 = stackalloc byte[4];
        WriteBothEndianInt16(buf16, 0x0506);
        Assert.Equal(0x0506, IsoConstants.Int16LsbMsbToInt(buf16));
    }

    [Fact]
    public void PrimaryVolume_ParsesAllLeBeFieldsIdentifiersTrimmingAndRootDirectory()
    {
        var buffer = new byte[2048];
        buffer[0] = IsoConstants.PRIMARY_VOLUME_ID;
        IsoConstants.STANDARD_ID.CopyTo(buffer, 1);
        buffer[6] = 1;
        Encoding.UTF8.GetBytes("PLAYSTATION".PadRight(32)).CopyTo(buffer, 8);
        Encoding.UTF8.GetBytes("GAME_DISC_01".PadRight(32)).CopyTo(buffer, 40);
        WriteBothEndianInt32(buffer.AsSpan(80, 8), 320000);
        WriteBothEndianInt16(buffer.AsSpan(120, 4), 2);
        WriteBothEndianInt16(buffer.AsSpan(124, 4), 1);
        WriteBothEndianInt16(buffer.AsSpan(128, 4), 2048);
        WriteBothEndianInt32(buffer.AsSpan(132, 8), 1024);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(140, 4), 19);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(144, 4), 20);
        BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(148, 4), 21);
        BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(152, 4), 22);

        var root = buffer.AsSpan(156, 34);
        root[0] = 34;
        root[1] = 0;
        WriteBothEndianInt32(root[2..10], 23);
        WriteBothEndianInt32(root[10..18], 4096);
        WriteBothEndianInt16(root[28..32], 1);
        root[32] = 1;
        root[33] = 0x00;

        var volume = new PrimaryVolume(buffer);

        Assert.Equal(1, volume.Type);
        Assert.Equal("CD001", volume.Identifier);
        Assert.Equal(1, volume.Version);
        Assert.Equal("PLAYSTATION", volume.SystemIdentifier);
        Assert.Equal("GAME_DISC_01", volume.VolumeIdentifier);
        Assert.Equal(320000, volume.VolumeSpaceSize);
        Assert.Equal(2, volume.VolumeSetSize);
        Assert.Equal(1, volume.VolumeSequenceNumber);
        Assert.Equal(2048, volume.LogicalBlockSize);
        Assert.Equal(1024, volume.PathTableSize);
        Assert.Equal(19, volume.PathTableLocation);
        Assert.Equal(20, volume.OptPathTableLocation);
        Assert.Equal(21, volume.PathTableBELbaLocation);
        Assert.Equal(22, volume.OptPathTableBELbaLocation);
        Assert.Equal(23u, volume.RootDirectory.Location);
        Assert.Equal(4096, volume.RootDirectory.DataLength);
    }

    [Fact]
    public void DirectoryRecord_StripsVersionSuffixAndParsesAllFields()
    {
        var nameBytes = Encoding.UTF8.GetBytes("SYSTEM.CNF;1");
        var buffer = new byte[33 + nameBytes.Length];
        buffer[0] = (byte)buffer.Length;
        buffer[1] = 2; // ExtendedAttributeRecordLength
        WriteBothEndianInt32(buffer.AsSpan(2, 8), 55);
        WriteBothEndianInt32(buffer.AsSpan(10, 8), 123);
        buffer[26] = 4; // InterleavedFileUnitSize
        buffer[27] = 8; // InterleaveGapSize
        WriteBothEndianInt16(buffer.AsSpan(28, 4), 3);
        buffer[32] = (byte)nameBytes.Length;
        nameBytes.CopyTo(buffer, 33);

        var record = new DirectoryRecord(buffer);

        Assert.Equal((byte)buffer.Length, record.RecordLength);
        Assert.Equal((byte)2, record.ExtendedAttributeRecordLength);
        Assert.Equal(55u, record.Location);
        Assert.Equal(123, record.DataLength);
        Assert.Equal((byte)4, record.InterleavedFileUnitSize);
        Assert.Equal((byte)8, record.InterleaveGapSize);
        Assert.Equal(3, record.VolumeSequenceNumber);
        Assert.Equal((byte)nameBytes.Length, record.FileNameLength);
        Assert.Equal("SYSTEM.CNF", record.FileName);
    }
}
