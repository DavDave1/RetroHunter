using System.Buffers.Binary;
using System.Text;
using DiskReader;
using DiskReader.IsoFS;
using IsoConstants = DiskReader.IsoFS.Constants;

namespace RetroHunter.Tests.DiskReaderTests;

public class RawIsoFileSystemProviderTests
{
    private const int SectorSize = IsoDiscReader.SectorSize;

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

    private static int WriteDirRecord(Span<byte> dest, uint extentLba, uint dataLength, bool isDir, string name)
    {
        var idBytes = Encoding.ASCII.GetBytes(name);
        var recordLength = 33 + idBytes.Length;
        if (recordLength % 2 != 0) recordLength++;

        dest[0] = (byte)recordLength;
        WriteBothEndianUInt32(dest[2..10], extentLba);
        WriteBothEndianUInt32(dest[10..18], dataLength);
        dest[25] = isDir ? (byte)0x02 : (byte)0x00;
        WriteBothEndianUInt16(dest[28..32], 1);
        dest[32] = (byte)idBytes.Length;
        idBytes.CopyTo(dest[33..]);
        return recordLength;
    }

    private static byte[] BuildPvdSector(uint rootDirLba, uint rootDirLength)
    {
        var pvd = new byte[SectorSize];
        pvd[0] = IsoConstants.PRIMARY_VOLUME_ID;
        IsoConstants.STANDARD_ID.CopyTo(pvd, 1);
        pvd[6] = 1;
        WriteBothEndianUInt16(pvd.AsSpan(128, 4), SectorSize);
        WriteDirRecord(pvd.AsSpan(156, 34), rootDirLba, rootDirLength, isDir: true, "\0");
        return pvd;
    }

    [Fact]
    public void TryCreate_FiltersBySessionAudioAndIsoSignature()
    {
        var validPvd = BuildPvdSector(18, SectorSize);

        // Non-ISO
        using (var nonIso = new FakeReader([CreateTrack(1, 1, TrackMode.Mode1)], []))
        {
            Assert.Null(RawIsoFileSystemProvider.TryCreate(nonIso));
            Assert.Throws<UnsupportedFormatException>(() => new RawIsoFileSystemProvider(nonIso));
        }

        // Audio-only track with ISO bytes ignored
        using (var audioOnly = new FakeReader([CreateTrack(1, 1, TrackMode.Audio)],
                   new() { [(0, 16)] = validPvd }))
        {
            Assert.Null(RawIsoFileSystemProvider.TryCreate(audioOnly));
        }

        // Session != 1 ignored
        using (var session2 = new FakeReader([CreateTrack(1, 2, TrackMode.Mode1)],
                   new() { [(0, 16)] = validPvd }))
        {
            Assert.Null(RawIsoFileSystemProvider.TryCreate(session2));
        }

        // Valid on track 1 after audio track 0
        using (var valid = new FakeReader(
                   [CreateTrack(1, 1, TrackMode.Audio), CreateTrack(2, 1, TrackMode.Mode1)],
                   new() { [(1, 16)] = validPvd }))
        {
            Assert.NotNull(RawIsoFileSystemProvider.TryCreate(valid));
        }
    }

    [Fact]
    public void ReadFile_RootNestedSeparatorsMultiSectorDirWithPaddingAndVolumeHeader()
    {
        const uint startLba = 100;
        const uint rootRelLba = 18;
        const uint subDirRelLba = 20;
        const uint rootFileRelLba = 21;
        const uint secondSectorFileRelLba = 22;

        var bootHeader = new byte[SectorSize];
        "RAW_ISO_HDR"u8.CopyTo(bootHeader);

        // Multi-sector root directory (2 sectors = 4096 bytes) with zero padding at end of sector 0
        var rootDir = new byte[SectorSize * 2];
        var off = WriteDirRecord(rootDir, startLba + rootRelLba, SectorSize * 2, true, "\0");
        off += WriteDirRecord(rootDir.AsSpan(off), startLba + rootFileRelLba, 4, false, "ROOT.BIN;1");
        WriteDirRecord(rootDir.AsSpan(off), startLba + subDirRelLba, SectorSize, true, "DIR");
        // Rest of sector 0 stays zero-padded; entry in sector 1 starts at offset 2048
        WriteDirRecord(rootDir.AsSpan(SectorSize), startLba + secondSectorFileRelLba, 5, false, "SEC2.TXT;1");

        var subDir = new byte[SectorSize];
        WriteDirRecord(subDir, startLba + rootFileRelLba, 4, false, "NEST.BIN;1");

        var sectors = new Dictionary<(int, uint), byte[]>
        {
            [(0, 0)] = bootHeader,
            [(0, 16)] = BuildPvdSector(startLba + rootRelLba, SectorSize * 2),
            [(0, rootRelLba)] = rootDir[..SectorSize],
            [(0, rootRelLba + 1)] = rootDir[SectorSize..],
            [(0, subDirRelLba)] = subDir,
            [(0, rootFileRelLba)] = [1, 2, 3, 4],
            [(0, secondSectorFileRelLba)] = [10, 20, 30, 40, 50]
        };

        using var reader = new FakeReader([CreateTrack(1, 1, TrackMode.Mode1, startLba)], sectors);
        var provider = RawIsoFileSystemProvider.TryCreate(reader);
        Assert.NotNull(provider);

        // Volume header comes from sector 0 of primary track
        Assert.Equal(bootHeader, provider.GetVolumeHeader());

        // Root, second-sector directory entry, nested with / and \
        Assert.Equal([1, 2, 3, 4], provider.ReadFile("ROOT.BIN"));
        Assert.Equal([10, 20, 30, 40, 50], provider.ReadFile("SEC2.TXT"));
        Assert.Equal([1, 2, 3, 4], provider.ReadFile("DIR/NEST.BIN"));
        Assert.Equal([1, 2, 3, 4], provider.ReadFile(@"DIR\NEST.BIN"));

        // Empty / missing paths
        Assert.Null(provider.ReadFile(""));
        Assert.Null(provider.ReadFile("///"));
        Assert.Null(provider.ReadFile("MISSING.BIN"));
        Assert.Null(provider.ReadFile("DIR/MISSING.BIN"));

        // GetChildren & GetChild on multi-sector directory
        var pvd = new PrimaryVolume(sectors[(0, 16)]);
        var children = provider.GetChildren(pvd.RootDirectory);
        Assert.Equal(4, children.Count);
        Assert.Equal("SEC2.TXT", children[^1].FileName);

        var found = provider.GetChild(pvd.RootDirectory, "SEC2.TXT");
        Assert.NotNull(found);
        Assert.Equal(5, found.DataLength);
        Assert.Null(provider.GetChild(pvd.RootDirectory, "NO_SUCH"));
    }

    [Fact]
    public void ReadFile_LocationBeforeStartLbaOrOutOfRange_ReturnsNullAndEmptyChildren()
    {
        const uint startLba = 100;
        var rootDir = new byte[SectorSize];
        var off = WriteDirRecord(rootDir, 50, 10, false, "BEFORE.BIN;1"); // absolute LBA < startLba
        WriteDirRecord(rootDir.AsSpan(off), startLba + 999, 10, false, "OOB.BIN;1"); // missing sector

        var sectors = new Dictionary<(int, uint), byte[]>
        {
            [(0, 16)] = BuildPvdSector(startLba + 18, SectorSize),
            [(0, 18)] = rootDir
        };

        using var reader = new FakeReader([CreateTrack(1, 1, TrackMode.Mode1, startLba)], sectors);
        var provider = new RawIsoFileSystemProvider(reader);

        Assert.Null(provider.ReadFile("BEFORE.BIN"));
        Assert.Null(provider.ReadFile("OOB.BIN"));

        var beforeStartDir = new DirectoryRecord(CreateDirRecordBytes(location: 10, length: SectorSize, "\0"));
        Assert.Empty(provider.GetChildren(beforeStartDir));
        Assert.Null(provider.GetChild(beforeStartDir, "ANY"));
    }

    private static byte[] CreateDirRecordBytes(uint location, uint length, string name)
    {
        var buf = new byte[64];
        WriteDirRecord(buf, location, length, true, name);
        return buf;
    }

    private static DiscTrack CreateTrack(int number, uint session, TrackMode mode, uint startLba = 0)
    {
        return new DiscTrack
        {
            TrackNumber = number,
            SessionNumber = session,
            Mode = mode,
            StartLba = startLba,
            FrameCount = 100,
            ByteLength = 100L * SectorSize,
            SectorSize = SectorSize,
            SectorHeaderSize = 0,
            UserDataSize = SectorSize
        };
    }

    private sealed class FakeReader(DiscTrack[] tracks, Dictionary<(int Track, uint Lba), byte[]> sectors) : IDiscReader
    {
        public IReadOnlyList<DiscTrack> Tracks => tracks;

        public bool ReadSector(int trackIndex, uint relativeLba, Span<byte> buffer)
        {
            return buffer.Length <= SectorSize && ReadData(trackIndex, relativeLba, buffer);
        }

        public bool ReadData(int trackIndex, uint relativeLba, Span<byte> buffer)
        {
            var written = 0;
            uint sectorOffset = 0;
            while (written < buffer.Length)
            {
                if (!sectors.TryGetValue((trackIndex, relativeLba + sectorOffset), out var data))
                    return false;

                var toCopy = Math.Min(SectorSize, buffer.Length - written);
                data.AsSpan(0, toCopy).CopyTo(buffer.Slice(written, toCopy));
                written += toCopy;
                sectorOffset++;
            }

            return true;
        }

        public List<string> GetAllTrackFiles() => ["fake.iso"];

        public void Dispose()
        {
        }
    }
}
