using System.Buffers.Binary;
using System.Text;
using DiskReader;
using DiskReader.IsoFS;

namespace RetroHunter.Tests.DiskReaderTests;

public class IsoImageFileSystemProviderTests
{
    private static byte[] BuildMinimalNestedIso(
        string rootFileName,
        byte[] rootContent,
        string dirName,
        string nestedFileName,
        byte[] nestedContent,
        byte[]? sector0Marker = null)
    {
        const int sectorSize = 2048;
        const uint totalSectors = 24;
        const uint rootDirSector = 18;
        const uint pathTableLSector = 19;
        const uint pathTableMSector = 20;
        const uint rootFileSector = 21;
        const uint subDirSector = 22;
        const uint nestedFileSector = 23;

        var image = new byte[totalSectors * sectorSize];
        sector0Marker?.CopyTo(image, 0);

        var pvd = image.AsSpan(16 * sectorSize, sectorSize);
        pvd[0] = 0x01;
        "CD001"u8.CopyTo(pvd[1..6]);
        pvd[6] = 0x01;
        Encoding.ASCII.GetBytes("TESTVOL".PadRight(32)).CopyTo(pvd[40..72]);
        WriteBothEndianUInt32(pvd[80..88], totalSectors);
        WriteBothEndianUInt16(pvd[120..124], 1);
        WriteBothEndianUInt16(pvd[124..128], 1);
        WriteBothEndianUInt16(pvd[128..132], sectorSize);
        WriteBothEndianUInt32(pvd[132..140], 10);
        BinaryPrimitives.WriteUInt32LittleEndian(pvd[140..144], pathTableLSector);
        BinaryPrimitives.WriteUInt32BigEndian(pvd[148..152], pathTableMSector);
        WriteDirectoryRecord(pvd[156..190], rootDirSector, sectorSize, isDirectory: true, [0x00]);
        pvd[881] = 0x01;

        var term = image.AsSpan(17 * sectorSize, sectorSize);
        term[0] = 0xFF;
        "CD001"u8.CopyTo(term[1..6]);
        term[6] = 0x01;

        var root = image.AsSpan((int)rootDirSector * sectorSize, sectorSize);
        var offset = WriteDirectoryRecord(root, rootDirSector, sectorSize, isDirectory: true, [0x00]);
        offset += WriteDirectoryRecord(root[offset..], rootDirSector, sectorSize, isDirectory: true, [0x01]);
        offset += WriteDirectoryRecord(root[offset..], rootFileSector, (uint)rootContent.Length, isDirectory: false,
            Encoding.ASCII.GetBytes($"{rootFileName};1"));
        WriteDirectoryRecord(root[offset..], subDirSector, sectorSize, isDirectory: true,
            Encoding.ASCII.GetBytes(dirName));

        var subDir = image.AsSpan((int)subDirSector * sectorSize, sectorSize);
        var subOffset = WriteDirectoryRecord(subDir, subDirSector, sectorSize, isDirectory: true, [0x00]);
        subOffset += WriteDirectoryRecord(subDir[subOffset..], rootDirSector, sectorSize, isDirectory: true, [0x01]);
        WriteDirectoryRecord(subDir[subOffset..], nestedFileSector, (uint)nestedContent.Length, isDirectory: false,
            Encoding.ASCII.GetBytes($"{nestedFileName};1"));

        var pathL = image.AsSpan((int)pathTableLSector * sectorSize, sectorSize);
        pathL[0] = 1;
        BinaryPrimitives.WriteUInt32LittleEndian(pathL[2..6], rootDirSector);
        BinaryPrimitives.WriteUInt16LittleEndian(pathL[6..8], 1);

        var pathM = image.AsSpan((int)pathTableMSector * sectorSize, sectorSize);
        pathM[0] = 1;
        BinaryPrimitives.WriteUInt32BigEndian(pathM[2..6], rootDirSector);
        BinaryPrimitives.WriteUInt16BigEndian(pathM[6..8], 1);

        rootContent.CopyTo(image.AsSpan((int)rootFileSector * sectorSize, rootContent.Length));
        nestedContent.CopyTo(image.AsSpan((int)nestedFileSector * sectorSize, nestedContent.Length));

        return image;
    }

    private static void WriteBothEndianUInt32(Span<byte> dest, uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(dest[..4], value);
        BinaryPrimitives.WriteUInt32BigEndian(dest[4..8], value);
    }

    private static void WriteBothEndianUInt16(Span<byte> dest, ushort value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(dest[..2], value);
        BinaryPrimitives.WriteUInt16BigEndian(dest[2..4], value);
    }

    private static int WriteDirectoryRecord(Span<byte> dest, uint extentLocation, uint dataLength, bool isDirectory,
        ReadOnlySpan<byte> identifier)
    {
        var recordLength = 33 + identifier.Length;
        if (recordLength % 2 != 0) recordLength++;

        dest[0] = (byte)recordLength;
        WriteBothEndianUInt32(dest[2..10], extentLocation);
        WriteBothEndianUInt32(dest[10..18], dataLength);
        dest[25] = isDirectory ? (byte)0x02 : (byte)0x00;
        WriteBothEndianUInt16(dest[28..32], 1);
        dest[32] = (byte)identifier.Length;
        identifier.CopyTo(dest[33..]);
        return recordLength;
    }

    [Fact]
    public void MemoryStream_ReadFileAndGetVolumeHeaderPreservesPosition()
    {
        var rootData = Encoding.UTF8.GetBytes("root payload");
        var nestedData = Encoding.UTF8.GetBytes("nested payload");
        var marker = "BOOT_HDR_MARKER"u8.ToArray();
        var iso = BuildMinimalNestedIso("ROOT.TXT", rootData, "SUB", "ITEM.BIN", nestedData, marker);

        using var stream = new TrackingMemoryStream(iso);
        using (var provider = new IsoImageFileSystemProvider(stream, leaveOpen: true))
        {
            Assert.Equal(rootData, provider.ReadFile("ROOT.TXT"));
            Assert.Equal(nestedData, provider.ReadFile(@"SUB\ITEM.BIN"));
            Assert.Null(provider.ReadFile("MISSING.TXT"));

            const long sentinelPosition = 12345;
            stream.Position = sentinelPosition;
            var volHeader = provider.GetVolumeHeader();
            Assert.Equal(sentinelPosition, stream.Position);
            Assert.Equal(IsoDiscReader.SectorSize, volHeader.Length);
            Assert.Equal(marker, volHeader[..marker.Length]);
        }

        Assert.Equal(0, stream.DisposeCount);
        Assert.True(stream.CanRead);
    }

    [Fact]
    public void DiscTrackStream_ReadFileAndGetVolumeHeader_WorksEndToEnd()
    {
        var rootData = Encoding.UTF8.GetBytes("via disc track stream");
        var nestedData = Encoding.UTF8.GetBytes("nested via track stream");
        var marker = "DISC_TRACK_HDR"u8.ToArray();
        var iso = BuildMinimalNestedIso("HELLO.TXT", rootData, "DIR", "DATA.BIN", nestedData, marker);

        using var discReader = new InMemoryDiscReader(iso);
        using var trackStream = new DiscTrackStream(discReader, 0);
        using var provider = new IsoImageFileSystemProvider(trackStream, leaveOpen: false);

        Assert.Equal(rootData, provider.ReadFile("HELLO.TXT"));
        Assert.Equal(nestedData, provider.ReadFile(@"DIR\DATA.BIN"));
        Assert.Null(provider.ReadFile("NOPE.BIN"));

        trackStream.Position = 4096;
        var header = provider.GetVolumeHeader();
        Assert.Equal(4096, trackStream.Position);
        Assert.Equal(marker, header[..marker.Length]);
    }

    [Fact]
    public void LeaveOpen_ControlsStreamDisposalOnDisposeAndConstructorFailure()
    {
        var iso = BuildMinimalNestedIso("A.TXT", [1, 2, 3], "D", "B.TXT", [4, 5, 6]);

        var owned = new TrackingMemoryStream(iso);
        var ownedProvider = new IsoImageFileSystemProvider(owned, leaveOpen: false);
        ownedProvider.Dispose();
        ownedProvider.Dispose();
        Assert.Equal(1, owned.DisposeCount);

        var borrowed = new TrackingMemoryStream(iso);
        using (var borrowedProvider = new IsoImageFileSystemProvider(borrowed, leaveOpen: true))
        {
            Assert.NotNull(borrowedProvider.ReadFile("A.TXT"));
        }

        Assert.Equal(0, borrowed.DisposeCount);

        // Constructor failure with leaveOpen: false disposes stream
        var badOwned = new TrackingMemoryStream(new byte[64]);
        Assert.ThrowsAny<Exception>(() => new IsoImageFileSystemProvider(badOwned, leaveOpen: false));
        Assert.Equal(1, badOwned.DisposeCount);

        // Constructor failure with leaveOpen: true leaves stream open
        var badBorrowed = new TrackingMemoryStream(new byte[64]);
        Assert.ThrowsAny<Exception>(() => new IsoImageFileSystemProvider(badBorrowed, leaveOpen: true));
        Assert.Equal(0, badBorrowed.DisposeCount);
    }

    [Fact]
    public void Constructor_InvalidStreamArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => new IsoImageFileSystemProvider((Stream)null!));
        Assert.Throws<ArgumentException>(() => new IsoImageFileSystemProvider(new NonSeekableStream()));
    }

    private sealed class TrackingMemoryStream(byte[] buffer) : MemoryStream(buffer, writable: false)
    {
        public int DisposeCount { get; private set; }

        protected override void Dispose(bool disposing)
        {
            DisposeCount++;
            base.Dispose(disposing);
        }
    }

    private sealed class NonSeekableStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => 0;
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class InMemoryDiscReader(byte[] image) : IDiscReader
    {
        private readonly DiscTrack[] _tracks =
        [
            new DiscTrack
            {
                TrackNumber = 1,
                SessionNumber = 1,
                Mode = TrackMode.Mode1,
                StartLba = 0,
                FrameCount = (uint)(image.Length / IsoDiscReader.SectorSize),
                ByteLength = image.Length,
                SectorSize = IsoDiscReader.SectorSize,
                SectorHeaderSize = 0,
                UserDataSize = IsoDiscReader.SectorSize
            }
        ];

        public IReadOnlyList<DiscTrack> Tracks => _tracks;

        public bool ReadSector(int trackIndex, uint relativeLba, Span<byte> buffer)
        {
            return trackIndex == 0 && buffer.Length <= IsoDiscReader.SectorSize && ReadData(trackIndex, relativeLba, buffer);
        }

        public bool ReadData(int trackIndex, uint relativeLba, Span<byte> buffer)
        {
            if (trackIndex != 0) return false;
            var offset = (long)relativeLba * IsoDiscReader.SectorSize;
            if (offset < 0 || image.Length - offset < buffer.Length) return false;
            image.AsSpan((int)offset, buffer.Length).CopyTo(buffer);
            return true;
        }

        public List<string> GetAllTrackFiles() => ["memory.iso"];

        public void Dispose()
        {
        }
    }
}
