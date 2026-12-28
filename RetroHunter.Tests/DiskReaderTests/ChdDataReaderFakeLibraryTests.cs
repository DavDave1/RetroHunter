using DiskReader;
using DiskReader.Chd;

namespace RetroHunter.Tests.DiskReaderTests;

public class ChdDataReaderFakeLibraryTests
{
    private const int ChdSectorSize = 2352 + 96;

    private static byte[] BuildHunk(int hunkIndex, int sectorsPerHunk, int headerSize = 16)
    {
        var hunk = new byte[sectorsPerHunk * ChdSectorSize];
        for (var s = 0; s < sectorsPerHunk; s++)
        {
            var lba = hunkIndex * sectorsPerHunk + s;
            var offset = s * ChdSectorSize;
            Array.Fill(hunk, (byte)0xCC, offset, headerSize);
            for (var i = 0; i < 2048; i++)
                hunk[offset + headerSize + i] = (byte)((lba * 19 + i * 3 + 1) & 0xFF);
        }

        return hunk;
    }

    [Fact]
    public void MetadataProbingOrder_FollowsCht2ThenChtrThenChgdThenDvd()
    {
        var fake = new FakeChdLibrary(hunkBytes: ChdSectorSize * 2, totalHunks: 4);
        fake.SetMetadata(ChdConstants.CDROM_TRACK_METADATA2_TAG, 0, "TRACK:1 TYPE:MODE1_RAW SUBTYPE:NONE FRAMES:2");
        fake.SetMetadata(ChdConstants.CDROM_TRACK_METADATA_TAG, 1, "TRACK:2 TYPE:MODE2 SUBTYPE:NONE FRAMES:2");
        fake.SetMetadata(ChdConstants.GDROM_TRACK_METADATA_TAG, 2, "TRACK:3 TYPE:AUDIO SUBTYPE:NONE FRAMES:1");

        using var reader = new ChdDataReader("virtual.chd", DiscReadMode.TreatAudioTracksAsData, fake);

        Assert.Equal(3, reader.Tracks.Count);
        Assert.Equal(0u, reader.Tracks[0].StartLba);
        Assert.Equal(2u, reader.Tracks[1].StartLba);
        Assert.Equal(4u, reader.Tracks[2].StartLba);
        Assert.Equal(["virtual.chd"], reader.GetAllTrackFiles());

        // Track 0: CHT2 hit immediately
        // Track 1: CHT2 miss -> CHTR hit
        // Track 2: CHT2 miss -> CHTR miss -> CHGD hit
        // Track 3: CHT2 miss -> CHTR miss -> CHGD miss -> DVD miss -> stop
        Assert.Equal(
        [
            (ChdConstants.CDROM_TRACK_METADATA2_TAG, 0u),
            (ChdConstants.CDROM_TRACK_METADATA2_TAG, 1u),
            (ChdConstants.CDROM_TRACK_METADATA_TAG, 1u),
            (ChdConstants.CDROM_TRACK_METADATA2_TAG, 2u),
            (ChdConstants.CDROM_TRACK_METADATA_TAG, 2u),
            (ChdConstants.GDROM_TRACK_METADATA_TAG, 2u),
            (ChdConstants.CDROM_TRACK_METADATA2_TAG, 3u),
            (ChdConstants.CDROM_TRACK_METADATA_TAG, 3u),
            (ChdConstants.GDROM_TRACK_METADATA_TAG, 3u),
            (ChdConstants.DVD_METADATA_TAG, 3u)
        ], fake.MetadataProbes);
    }

    [Fact]
    public void MetadataProbing_DvdTag_CreatesSingleDvdTrack()
    {
        var fake = new FakeChdLibrary(hunkBytes: 2048, totalHunks: 1_000_000);
        fake.SetMetadata(ChdConstants.DVD_METADATA_TAG, 0, "DVD");

        using var reader = new ChdDataReader("movie.chd", DiscReadMode.SkipAudioTracks, fake);

        Assert.Single(reader.Tracks);
        Assert.Equal(0, reader.Tracks[0].TrackNumber);
        Assert.Equal(TrackMode.Mode1, reader.Tracks[0].Mode);
        Assert.Equal(1_000_000u, reader.Tracks[0].FrameCount);
        Assert.Equal(2048L * 1_000_000L, reader.Tracks[0].ByteLength);
    }

    [Fact]
    public void HunkCaching_ReadsEachHunkOnlyWhileActiveAndHandlesSubSectorStreamReads()
    {
        const int sectorsPerHunk = 2;
        var fake = new FakeChdLibrary(hunkBytes: (uint)(ChdSectorSize * sectorsPerHunk), totalHunks: 2);
        fake.SetMetadata(ChdConstants.CDROM_TRACK_METADATA2_TAG, 0, "TRACK:1 TYPE:MODE1 SUBTYPE:NONE FRAMES:4");
        fake.Hunks[0] = BuildHunk(0, sectorsPerHunk);
        fake.Hunks[1] = BuildHunk(1, sectorsPerHunk);

        using var reader = new ChdDataReader("cached.chd", DiscReadMode.SkipAudioTracks, fake);
        using var stream = new DiscTrackStream(reader, 0);

        // Two sub-sector reads inside hunk 0 -> single ReadHunk(0)
        var a = new byte[100];
        var b = new byte[200];
        Assert.Equal(100, stream.Read(a));
        Assert.Equal(200, stream.Read(b));
        Assert.Equal([0u], fake.ReadHunkCalls);

        // Read into hunk 0 sector 1 -> still cached
        var sector1 = new byte[2048];
        Assert.True(reader.ReadData(0, 1, sector1));
        Assert.Equal([0u], fake.ReadHunkCalls);

        // Read sector 2 (hunk 1) -> loads hunk 1
        var sector2 = new byte[2048];
        Assert.True(reader.ReadData(0, 2, sector2));
        Assert.Equal([0u, 1u], fake.ReadHunkCalls);

        // Read sector 3 (hunk 1) -> cached
        var sector3 = new byte[2048];
        Assert.True(reader.ReadData(0, 3, sector3));
        Assert.Equal([0u, 1u], fake.ReadHunkCalls);

        // Back to hunk 0 -> reloads hunk 0
        var sector0 = new byte[2048];
        Assert.True(reader.ReadData(0, 0, sector0));
        Assert.Equal([0u, 1u, 0u], fake.ReadHunkCalls);

        // Empty buffers succeed without reading
        Assert.True(reader.ReadData(0, 0, []));
        Assert.True(reader.ReadSector(0, 0, []));
        Assert.Equal(3, fake.ReadHunkCalls.Count);
    }

    [Fact]
    public void TrackFiltering_SkipAudioTracks_PreservesStartLbaAndRejectsOutOfRange()
    {
        var fake = new FakeChdLibrary(hunkBytes: ChdSectorSize, totalHunks: 3);
        fake.SetMetadata(ChdConstants.CDROM_TRACK_METADATA2_TAG, 0, "TRACK:1 TYPE:AUDIO SUBTYPE:NONE FRAMES:1");
        fake.SetMetadata(ChdConstants.CDROM_TRACK_METADATA2_TAG, 1, "TRACK:2 TYPE:MODE1 SUBTYPE:NONE FRAMES:2");
        fake.Hunks[0] = BuildHunk(0, 1, headerSize: 0);
        fake.Hunks[1] = BuildHunk(1, 1, headerSize: 16);
        fake.Hunks[2] = BuildHunk(2, 1, headerSize: 16);

        using var reader = new ChdDataReader("mixed.chd", DiscReadMode.SkipAudioTracks, fake);

        Assert.Single(reader.Tracks);
        Assert.Equal(2, reader.Tracks[0].TrackNumber);
        Assert.Equal(1u, reader.Tracks[0].StartLba);

        var data = new byte[16];
        Assert.True(reader.ReadData(0, 0, data));
        Assert.Equal(fake.Hunks[1][16..32], data);

        // Out-of-range track and LBA
        Assert.False(reader.ReadData(1, 0, data));
        Assert.False(reader.ReadData(0, 2, data));
        Assert.False(reader.ReadSector(0, 2, data));
        Assert.False(reader.ReadData(0, 1, new byte[2049]));
    }

    [Fact]
    public void FailedReadHunk_ReturnsFalseAndDoesNotCache()
    {
        var fake = new FakeChdLibrary(hunkBytes: ChdSectorSize, totalHunks: 1) { FailReadHunk = true };
        fake.SetMetadata(ChdConstants.CDROM_TRACK_METADATA2_TAG, 0, "TRACK:1 TYPE:MODE1 SUBTYPE:NONE FRAMES:1");
        fake.Hunks[0] = BuildHunk(0, 1);

        using var reader = new ChdDataReader("badread.chd", DiscReadMode.SkipAudioTracks, fake);

        var buf = new byte[16];
        Assert.False(reader.ReadData(0, 0, buf));
        Assert.Equal([0u], fake.ReadHunkCalls);

        fake.FailReadHunk = false;
        Assert.True(reader.ReadData(0, 0, buf));
        Assert.Equal([0u, 0u], fake.ReadHunkCalls);
        Assert.Equal(fake.Hunks[0][16..32], buf);
    }

    [Fact]
    public void FailedOpen_ThrowsDiskReaderExceptionAndDisposesReturnedHandle()
    {
        var failingWithHandle = new FakeChdLibrary(ChdSectorSize, 1) { OpenResult = -1, ReturnHandleOnOpenFailure = true };
        Assert.Throws<DiskReaderException>(() =>
            new ChdDataReader("bad.chd", DiscReadMode.SkipAudioTracks, failingWithHandle));
        Assert.Equal(1, failingWithHandle.Handle.DisposeCount);

        var nullHandle = new FakeChdLibrary(ChdSectorSize, 1) { OpenResult = 0, ReturnNullHandle = true };
        Assert.Throws<DiskReaderException>(() =>
            new ChdDataReader("null.chd", DiscReadMode.SkipAudioTracks, nullHandle));
    }

    [Fact]
    public void ConstructorErrorAndDoubleDispose_DisposeHandleOnceAndBlockReadsAfterDispose()
    {
        var badMeta = new FakeChdLibrary(ChdSectorSize, 1);
        badMeta.SetMetadata(ChdConstants.CDROM_TRACK_METADATA2_TAG, 0, "CORRUPT");
        Assert.Throws<DiskReaderException>(() =>
            new ChdDataReader("corrupt.chd", DiscReadMode.SkipAudioTracks, badMeta));
        Assert.Equal(1, badMeta.Handle.DisposeCount);

        var headerBoom = new FakeChdLibrary(ChdSectorSize, 1) { ThrowOnGetHeader = true };
        Assert.Throws<InvalidOperationException>(() =>
            new ChdDataReader("header.chd", DiscReadMode.SkipAudioTracks, headerBoom));
        Assert.Equal(1, headerBoom.Handle.DisposeCount);

        var good = new FakeChdLibrary(ChdSectorSize, 1);
        good.SetMetadata(ChdConstants.CDROM_TRACK_METADATA2_TAG, 0, "TRACK:1 TYPE:MODE1 SUBTYPE:NONE FRAMES:1");
        good.Hunks[0] = BuildHunk(0, 1);

        var reader = new ChdDataReader("good.chd", DiscReadMode.SkipAudioTracks, good);
        reader.Dispose();
        reader.Dispose();
        Assert.Equal(1, good.Handle.DisposeCount);
        Assert.False(reader.ReadData(0, 0, new byte[16]));
        Assert.False(reader.ReadSector(0, 0, new byte[16]));
    }

    private sealed class FakeChdHandle : IChdHandle
    {
        public int DisposeCount { get; private set; }

        public void Dispose()
        {
            DisposeCount++;
        }
    }

    private sealed class FakeChdLibrary(uint hunkBytes, uint totalHunks) : IChdLibrary
    {
        private readonly Dictionary<(uint Tag, uint Index), string> _metadata = [];

        public FakeChdHandle Handle { get; } = new();
        public int OpenResult { get; set; }
        public bool ReturnHandleOnOpenFailure { get; set; }
        public bool ReturnNullHandle { get; set; }
        public bool ThrowOnGetHeader { get; set; }
        public bool FailReadHunk { get; set; }
        public Dictionary<uint, byte[]> Hunks { get; } = [];
        public List<(uint Tag, uint Index)> MetadataProbes { get; } = [];
        public List<uint> ReadHunkCalls { get; } = [];

        public void SetMetadata(uint tag, uint index, string value)
        {
            _metadata[(tag, index)] = value;
        }

        public int Open(string filePath, out IChdHandle? handle)
        {
            if (ReturnNullHandle)
            {
                handle = null;
                return OpenResult;
            }

            if (OpenResult != 0 && !ReturnHandleOnOpenFailure)
            {
                handle = null;
                return OpenResult;
            }

            handle = Handle;
            return OpenResult;
        }

        public ChdHeader GetHeader(IChdHandle handle)
        {
            if (ThrowOnGetHeader)
                throw new InvalidOperationException("Header read failed");

            return new ChdHeader
            {
                hunkbytes = hunkBytes,
                totalhunks = totalHunks
            };
        }

        public bool TryGetMetadata(IChdHandle handle, uint tag, uint index, out string metadata)
        {
            MetadataProbes.Add((tag, index));
            if (_metadata.TryGetValue((tag, index), out var value))
            {
                metadata = value;
                return true;
            }

            metadata = string.Empty;
            return false;
        }

        public bool ReadHunk(IChdHandle handle, uint hunkIndex, byte[] buffer)
        {
            ReadHunkCalls.Add(hunkIndex);
            if (FailReadHunk || !Hunks.TryGetValue(hunkIndex, out var data))
                return false;

            data.CopyTo(buffer, 0);
            return true;
        }
    }
}
