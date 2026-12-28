using System.Buffers.Binary;
using System.Text;
using DiskReader;
using DiskReader.OperaFS;

namespace RetroHunter.Tests.DiskReaderTests;

public class OperaFileSystemTypesTests
{
    private static readonly byte[] OperaSignature = [0x01, 0x5A, 0x5A, 0x5A, 0x5A, 0x5A, 0x01];

    private static byte[] BuildValidVolumeHeader()
    {
        var data = new byte[VolumeHeaderInfo.HeaderSize];
        OperaSignature.CopyTo(data, 0);
        Encoding.UTF8.GetBytes("3DO Game").CopyTo(data, 8);
        Encoding.UTF8.GetBytes("TEST_LABEL").CopyTo(data, 40);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(76, 4), 2048u);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(80, 4), 32000u);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(84, 4), 0x00001234u);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(88, 4), 3u);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(92, 4), 2048u);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(96, 4), 1u);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(100, 4), 50u);
        return data;
    }

    [Fact]
    public void VolumeHeaderInfo_ValidHeader_ParsesAllBigEndianFields()
    {
        var data = BuildValidVolumeHeader();

        Assert.True(VolumeHeaderInfo.HasValidIdentifier(data));
        Assert.True(VolumeHeaderInfo.TryParse(data, out var info));
        Assert.Equal("3DO Game", info.Comment);
        Assert.Equal("TEST_LABEL", info.Label);
        Assert.Equal(2048u, info.BlockSize);
        Assert.Equal(32000u, info.BlockCount);
        Assert.Equal(0x00001234u, info.RootDirectoryIdentifier);
        Assert.Equal(3u, info.RootDirectoryBlocksCount);
        Assert.Equal(2048u, info.RootDirectoryBlockSize);
        Assert.Equal(1u, info.RootDirectoryCopiesCount);
        Assert.Equal(50u, info.RootDirectoryFirstCopyLocation);
    }

    [Fact]
    public void VolumeHeaderInfo_InvalidLengthOrSignature_TryParseReturnsFalseAndCtorThrows()
    {
        var tooShort = new byte[VolumeHeaderInfo.HeaderSize - 1];
        Assert.False(VolumeHeaderInfo.TryParse(tooShort, out var shortResult));
        Assert.Null(shortResult);
        Assert.Throws<ArgumentException>(() => new VolumeHeaderInfo(tooShort));

        var badSignature = new byte[VolumeHeaderInfo.HeaderSize];
        Assert.False(VolumeHeaderInfo.HasValidIdentifier(badSignature));
        Assert.False(VolumeHeaderInfo.TryParse(badSignature, out var badSigResult));
        Assert.Null(badSigResult);
        Assert.Throws<UnsupportedFormatException>(() => new VolumeHeaderInfo(badSignature));

        Assert.False(VolumeHeaderInfo.HasValidIdentifier([0x01, 0x5A]));
    }

    [Fact]
    public void OperaFsDirectoryHeader_ParsesSignedFieldsAndRejectsShortBuffer()
    {
        var data = new byte[OperaFsDirectoryHeader.HeaderSize];
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(0, 4), -5);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(4, 4), 12);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(8, 4), 0x80000001u);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(12, 4), 400u);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(16, 4), 20u);

        var header = new OperaFsDirectoryHeader(data);
        Assert.Equal(-5, header.NextBlock);
        Assert.Equal(12, header.PreviousBlock);
        Assert.Equal(0x80000001u, header.Flags);
        Assert.Equal(400u, header.DirectoryEndOffset);
        Assert.Equal(20u, header.DirectoryStartOffset);

        Assert.Throws<ArgumentException>(() => new OperaFsDirectoryHeader(new byte[OperaFsDirectoryHeader.HeaderSize - 1]));
    }

    [Theory]
    [InlineData(0x00000002u, true, false, false, false)]
    [InlineData(0x00000007u, true, true, false, false)]
    [InlineData(0x40000002u, true, false, true, false)]
    [InlineData(0x80000002u, true, false, false, true)]
    [InlineData(0xC0000007u, true, true, true, true)]
    [InlineData(0x00000000u, false, false, false, false)]
    public void OperaFsEntry_FlagHelpers_ReflectBitMasks(
        uint flags,
        bool isFile,
        bool isDir,
        bool isLastEntry,
        bool isLastEntryInBlock)
    {
        var data = new byte[OperaFsEntry.EntrySize];
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(0, 4), flags);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(4, 4), 99u);
        Encoding.ASCII.GetBytes("data").CopyTo(data, 8);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(12, 4), 2048u);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(16, 4), 512u);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(20, 4), 1u);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(24, 4), 2u);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(28, 4), 4u);
        Encoding.ASCII.GetBytes("LaunchMe").CopyTo(data, 32);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(64, 4), 3u);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(68, 4), 77u);

        var entry = new OperaFsEntry(data);
        Assert.Equal(isFile, entry.IsFile());
        Assert.Equal(isDir, entry.IsDir());
        Assert.Equal(isLastEntry, entry.IsLastEntry());
        Assert.Equal(isLastEntryInBlock, entry.IsLastEntryInBlock());
        Assert.Equal(99u, entry.Identifier);
        Assert.Equal("data", entry.EntryType);
        Assert.Equal(2048u, entry.BlockSize);
        Assert.Equal(512u, entry.ByteCount);
        Assert.Equal(1u, entry.BlockCount);
        Assert.Equal(2u, entry.Burst);
        Assert.Equal(4u, entry.Gap);
        Assert.Equal("LaunchMe", entry.FileName);
        Assert.Equal(3u, entry.CopiesCount);
        Assert.Equal(77u, entry.Offset);
    }

    [Fact]
    public void OperaFsEntry_ShortBuffer_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new OperaFsEntry(new byte[OperaFsEntry.EntrySize - 1]));
    }

    [Fact]
    public void OperaFsDirectory_HandlesNullHeaderAndOptionalEntries()
    {
        Assert.Throws<ArgumentNullException>(() => new OperaFsDirectory(null!));

        var header = new OperaFsDirectoryHeader(new byte[OperaFsDirectoryHeader.HeaderSize]);
        var emptyDir = new OperaFsDirectory(header);
        Assert.Same(header, emptyDir.Header);
        Assert.Empty(emptyDir.Entries);

        var entry = new OperaFsEntry(new byte[OperaFsEntry.EntrySize]);
        var populatedDir = new OperaFsDirectory(header, [entry]);
        Assert.Single(populatedDir.Entries);
        Assert.Same(entry, populatedDir.Entries[0]);
    }
}
