using System.Buffers.Binary;
using System.Text;
using DiskReader;
using DiskReader.OperaFS;

namespace RetroHunter.Tests.DiskReaderTests;

public class OperaFileSystemProviderTests
{
    private const int SectorSize = 2048;
    private static readonly byte[] OperaSig = [0x01, 0x5A, 0x5A, 0x5A, 0x5A, 0x5A, 0x01];

    private static byte[] BuildVolumeHeaderSector(uint rootDirLocation)
    {
        var sector = new byte[SectorSize];
        OperaSig.CopyTo(sector, 0);
        Encoding.UTF8.GetBytes("TEST").CopyTo(sector, 40);
        BinaryPrimitives.WriteUInt32BigEndian(sector.AsSpan(76, 4), SectorSize);
        BinaryPrimitives.WriteUInt32BigEndian(sector.AsSpan(100, 4), rootDirLocation);
        return sector;
    }

    private static int WriteEntry(Span<byte> dest, uint flags, string name, uint byteCount, uint offset,
        uint copiesCount = 0, bool writeCopyOffsets = true)
    {
        var entry = dest[..OperaFsEntry.EntrySize];
        BinaryPrimitives.WriteUInt32BigEndian(entry[..4], flags);
        BinaryPrimitives.WriteUInt32BigEndian(entry[16..20], byteCount);
        Encoding.ASCII.GetBytes(name).CopyTo(entry[32..64]);
        BinaryPrimitives.WriteUInt32BigEndian(entry[64..68], copiesCount);
        BinaryPrimitives.WriteUInt32BigEndian(entry[68..72], offset);

        var written = OperaFsEntry.EntrySize;
        if (writeCopyOffsets)
        {
            for (uint i = 0; i < copiesCount; i++)
            {
                BinaryPrimitives.WriteUInt32BigEndian(dest.Slice(written, 4), offset + i + 1);
                written += 4;
            }
        }

        return written;
    }

    [Fact]
    public void TryCreate_FiltersBySessionAudioAndOperaSignature()
    {
        var validHeader = BuildVolumeHeaderSector(2);

        using (var nonOpera = new FakeReader([CreateTrack(1, 1, TrackMode.Mode1, 10)], []))
        {
            Assert.Null(OperaFileSystemProvider.TryCreate(nonOpera));
            Assert.Throws<UnsupportedFormatException>(() => new OperaFileSystemProvider(nonOpera));
        }

        using (var audioOnly = new FakeReader([CreateTrack(1, 1, TrackMode.Audio, 10)],
                   new() { [(0, 0)] = validHeader }))
        {
            Assert.Null(OperaFileSystemProvider.TryCreate(audioOnly));
        }

        using (var session2 = new FakeReader([CreateTrack(1, 2, TrackMode.Mode1, 10)],
                   new() { [(0, 0)] = validHeader }))
        {
            Assert.Null(OperaFileSystemProvider.TryCreate(session2));
        }

        using (var valid = new FakeReader(
                   [CreateTrack(1, 1, TrackMode.Audio, 10), CreateTrack(2, 1, TrackMode.Mode1, 10)],
                   new() { [(1, 0)] = validHeader }))
        {
            Assert.NotNull(OperaFileSystemProvider.TryCreate(valid));
        }
    }

    [Fact]
    public void ReadFile_RootNestedCopiesCountNonZeroStartLbaAndVolumeHeader()
    {
        const uint startLba = 200;
        var payload = Encoding.UTF8.GetBytes("3DO_OPERA_PAYLOAD");

        var volHeader = BuildVolumeHeaderSector(startLba + 1);

        var rootDir = new byte[SectorSize];
        var pos = OperaFsDirectoryHeader.HeaderSize;
        // First entry has CopiesCount = 2 -> skips 8 bytes of extra copy offsets before next entry
        pos += WriteEntry(rootDir.AsSpan(pos), flags: 0x00000007u, "SUB", byteCount: 0, offset: startLba + 2,
            copiesCount: 2);
        WriteEntry(rootDir.AsSpan(pos), flags: 0x40000002u, "ROOT.BIN", byteCount: (uint)payload.Length,
            offset: startLba + 3);

        var subDir = new byte[SectorSize];
        WriteEntry(subDir.AsSpan(OperaFsDirectoryHeader.HeaderSize), flags: 0x40000002u, "GAME.BIN",
            byteCount: (uint)payload.Length, offset: startLba + 3);

        var fileSector = new byte[SectorSize];
        payload.CopyTo(fileSector, 0);

        var sectors = new Dictionary<(int, uint), byte[]>
        {
            [(0, 0)] = volHeader,
            [(0, 1)] = rootDir,
            [(0, 2)] = subDir,
            [(0, 3)] = fileSector
        };

        using var reader = new FakeReader([CreateTrack(1, 1, TrackMode.Mode1, frameCount: 4, startLba)], sectors);
        var provider = OperaFileSystemProvider.TryCreate(reader);
        Assert.NotNull(provider);

        var returnedHeader = provider.GetVolumeHeader();
        Assert.Equal(VolumeHeaderInfo.HeaderSize, returnedHeader.Length);
        Assert.Equal(OperaSig, returnedHeader[..OperaSig.Length]);

        Assert.Equal(payload, provider.ReadFile("ROOT.BIN"));
        Assert.Equal(payload, provider.ReadFile("SUB/GAME.BIN"));
        Assert.Equal(payload, provider.ReadFile(@"SUB\GAME.BIN"));

        Assert.Null(provider.ReadFile(""));
        Assert.Null(provider.ReadFile("///"));
        Assert.Null(provider.ReadFile("MISSING.BIN"));
        Assert.Null(provider.ReadFile("SUB/MISSING.BIN"));
    }

    [Fact]
    public void ReadFile_OffsetBeforeStartLbaOrTruncatedStream_ReturnsNull()
    {
        const uint startLba = 100;
        var volHeader = BuildVolumeHeaderSector(startLba + 1);

        var rootDir = new byte[SectorSize];
        var pos = OperaFsDirectoryHeader.HeaderSize;
        pos += WriteEntry(rootDir.AsSpan(pos), flags: 0x00000002u, "BEFORE", byteCount: 16, offset: 50); // < startLba
        pos += WriteEntry(rootDir.AsSpan(pos), flags: 0x00000002u, "HUGE", byteCount: 8192, offset: startLba + 2);
        WriteEntry(rootDir.AsSpan(pos), flags: 0x40000007u, "BADDIR", byteCount: 0, offset: 10); // < startLba

        var sectors = new Dictionary<(int, uint), byte[]>
        {
            [(0, 0)] = volHeader,
            [(0, 1)] = rootDir,
            [(0, 2)] = new byte[SectorSize]
        };

        using var reader = new FakeReader([CreateTrack(1, 1, TrackMode.Mode1, frameCount: 3, startLba)], sectors);
        var provider = new OperaFileSystemProvider(reader);

        Assert.Null(provider.ReadFile("BEFORE"));
        Assert.Null(provider.ReadFile("HUGE"));
        Assert.Null(provider.ReadFile("BADDIR/FILE"));
    }

    [Fact]
    public void ReadFile_CopiesCountSkipsPastEndOfStream_ReturnsNull()
    {
        var volHeader = BuildVolumeHeaderSector(1);

        var rootDir = new byte[SectorSize];
        // Claims huge CopiesCount so skip exceeds stream length
        WriteEntry(rootDir.AsSpan(OperaFsDirectoryHeader.HeaderSize), flags: 0x00000002u, "FIRST",
            byteCount: 4, offset: 1, copiesCount: 10_000, writeCopyOffsets: false);

        var sectors = new Dictionary<(int, uint), byte[]>
        {
            [(0, 0)] = volHeader,
            [(0, 1)] = rootDir
        };

        using var reader = new FakeReader([CreateTrack(1, 1, TrackMode.Mode1, frameCount: 2, startLba: 0)], sectors);
        var provider = new OperaFileSystemProvider(reader);

        Assert.Null(provider.ReadFile("FIRST"));
    }

    private static DiscTrack CreateTrack(int number, uint session, TrackMode mode, uint frameCount, uint startLba = 0)
    {
        return new DiscTrack
        {
            TrackNumber = number,
            SessionNumber = session,
            Mode = mode,
            StartLba = startLba,
            FrameCount = frameCount,
            ByteLength = (long)frameCount * SectorSize,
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

        public List<string> GetAllTrackFiles() => ["fake.opera"];

        public void Dispose()
        {
        }
    }
}
