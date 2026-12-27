using DiskReader;
using DiskReader.BinCue;
using DiskReader.Chd;

namespace RetroHunter.Tests.DiskReaderTests;

public class ChdDataReaderTests
{
    private const int ChdSectorSize = 2352 + 96; // ChdConstants.CHD_CD_SECTOR_DATA_SIZE

    private static byte[][] BuildHunks(int hunkCount, int sectorsPerHunk, Func<int, byte[]> buildSectorPayload,
        int headerSize)
    {
        var hunks = new byte[hunkCount][];
        for (var h = 0; h < hunkCount; h++)
        {
            var hunk = new byte[sectorsPerHunk * ChdSectorSize];
            for (var s = 0; s < sectorsPerHunk; s++)
            {
                var lba = h * sectorsPerHunk + s;
                var sectorOffset = s * ChdSectorSize;
                // Fill header bytes with sentinel so accidental offset bugs fail immediately
                Array.Fill(hunk, (byte)0xEE, sectorOffset, headerSize);
                var payload = buildSectorPayload(lba);
                payload.CopyTo(hunk, sectorOffset + headerSize);
            }

            hunks[h] = hunk;
        }

        return hunks;
    }

    private static byte[] BuildDeterministicPayload(int lba, int payloadSize)
    {
        var data = new byte[payloadSize];
        for (var i = 0; i < payloadSize; i++)
            data[i] = (byte)((lba * 37 + i * 13 + 7) & 0xFF);
        return data;
    }

    private static Func<uint, byte[], bool> CreateHunkReader(byte[][] hunks, List<uint>? requestedHunks = null)
    {
        return (hunkIndex, buffer) =>
        {
            requestedHunks?.Add(hunkIndex);
            if (hunkIndex >= hunks.Length) return false;
            hunks[hunkIndex].CopyTo(buffer, 0);
            return true;
        };
    }

    private static Track CreateTrack(
        int trackNr,
        Track.ETrackType trackType,
        long trackSize,
        int sectorSize = ChdSectorSize,
        uint sessionNr = 1)
    {
        return new Track
        {
            TrackNr = trackNr,
            TrackType = trackType,
            TrackSize = trackSize,
            SectorSize = sectorSize,
            SessionNr = sessionNr
        };
    }

    [Theory]
    [InlineData(Track.ETrackType.Mode1, 16)]
    [InlineData(Track.ETrackType.Mode2, 24)]
    public void Read_ConsecutiveSubSectorReads_ReturnContiguousBytes(Track.ETrackType trackType, int headerSize)
    {
        const int sectorsPerHunk = 2;
        var payloads = Enumerable.Range(0, 4).Select(lba => BuildDeterministicPayload(lba, 2048)).ToArray();
        var hunks = BuildHunks(2, sectorsPerHunk, lba => payloads[lba], headerSize);
        var tracks = new[] { CreateTrack(1, trackType, 4) };

        using var reader = new ChdDataReader(
            "test.chd",
            DiskImage.ReadMode.SkipAudioTracks,
            sectorsPerHunk * ChdSectorSize,
            tracks,
            CreateHunkReader(hunks));

        Assert.True(reader.Seek(0));

        var first = new byte[20];
        var second = new byte[72];
        Assert.True(reader.Read(first));
        Assert.True(reader.Read(second));

        Assert.Equal(payloads[0][..20], first);
        Assert.Equal(payloads[0][20..92], second);
    }

    [Fact]
    public void Read_SubSectorReadsSpanningSectorAndHunkBoundaries_ReturnContiguousBytes()
    {
        const int sectorsPerHunk = 2;
        const int hunkCount = 3;
        var totalSectors = sectorsPerHunk * hunkCount;
        var payloads = Enumerable.Range(0, totalSectors).Select(lba => BuildDeterministicPayload(lba, 2048)).ToArray();
        var hunks = BuildHunks(hunkCount, sectorsPerHunk, lba => payloads[lba], headerSize: 16);
        var tracks = new[] { CreateTrack(1, Track.ETrackType.Mode1, totalSectors) };

        using var reader = new ChdDataReader(
            "test.chd",
            DiskImage.ReadMode.SkipAudioTracks,
            sectorsPerHunk * ChdSectorSize,
            tracks,
            CreateHunkReader(hunks));

        Assert.True(reader.Seek(1));

        // 20 B + 72 B within sector 1 (hunk 0)
        var part1 = new byte[20];
        var part2 = new byte[72];
        // Cross from sector 1 (hunk 0) across sector 2 & 3 (hunk 1) into sector 4 (hunk 2)
        var part3 = new byte[2048 - 92 + 2048 + 2048 + 150];
        Assert.True(reader.Read(part1));
        Assert.True(reader.Read(part2));
        Assert.True(reader.Read(part3));

        var expectedStream = payloads[1].Concat(payloads[2]).Concat(payloads[3]).Concat(payloads[4]).ToArray();
        Assert.Equal(expectedStream[..20], part1);
        Assert.Equal(expectedStream[20..92], part2);
        Assert.Equal(expectedStream[92..(92 + part3.Length)], part3);
    }

    [Fact]
    public void Read_EndingOnExactSectorBoundary_AdvancesProperlyOnNextReadAndDoesNotSeekPastEof()
    {
        const int sectorsPerHunk = 2;
        var payloads = Enumerable.Range(0, 2).Select(lba => BuildDeterministicPayload(lba, 2048)).ToArray();
        var hunks = BuildHunks(1, sectorsPerHunk, lba => payloads[lba], headerSize: 16);
        var requestedHunks = new List<uint>();
        var tracks = new[] { CreateTrack(1, Track.ETrackType.Mode1, 2) };

        using var reader = new ChdDataReader(
            "test.chd",
            DiskImage.ReadMode.SkipAudioTracks,
            sectorsPerHunk * ChdSectorSize,
            tracks,
            CreateHunkReader(hunks, requestedHunks));

        Assert.True(reader.Seek(0));

        var head = new byte[20];
        var restOfSector0 = new byte[2048 - 20];
        var startOfSector1 = new byte[64];
        var restOfSector1 = new byte[2048 - 64];

        Assert.True(reader.Read(head));
        Assert.True(reader.Read(restOfSector0));
        Assert.True(reader.Read(startOfSector1));
        Assert.True(reader.Read(restOfSector1));

        Assert.Equal(payloads[0][..20], head);
        Assert.Equal(payloads[0][20..], restOfSector0);
        Assert.Equal(payloads[1][..64], startOfSector1);
        Assert.Equal(payloads[1][64..], restOfSector1);
        // Only hunk 0 should have been requested while finishing right at EOF.
        Assert.Equal([0u], requestedHunks);

        // Reading beyond the last available hunk fails cleanly.
        var beyondEof = new byte[1];
        Assert.False(reader.Read(beyondEof));
    }

    [Fact]
    public void Seek_SameLba_ResetsPositionInSector()
    {
        const int sectorsPerHunk = 2;
        var payloads = Enumerable.Range(0, 2).Select(lba => BuildDeterministicPayload(lba, 2048)).ToArray();
        var hunks = BuildHunks(1, sectorsPerHunk, lba => payloads[lba], headerSize: 16);
        var tracks = new[] { CreateTrack(1, Track.ETrackType.Mode1, 2) };

        using var reader = new ChdDataReader(
            "test.chd",
            DiskImage.ReadMode.SkipAudioTracks,
            sectorsPerHunk * ChdSectorSize,
            tracks,
            CreateHunkReader(hunks));

        Assert.True(reader.Seek(0));
        var firstRead = new byte[20];
        Assert.True(reader.Read(firstRead));
        Assert.Equal(payloads[0][..20], firstRead);

        Assert.True(reader.Seek(0));
        var secondRead = new byte[20];
        Assert.True(reader.Read(secondRead));
        Assert.Equal(payloads[0][..20], secondRead);
    }

    [Fact]
    public void Read_AudioTrack_UsesFullSectorRawSize()
    {
        const int sectorsPerHunk = 2;
        const int audioSectorSize = 2352;
        var payloads = Enumerable.Range(0, 2).Select(lba => BuildDeterministicPayload(lba, audioSectorSize)).ToArray();
        var hunks = BuildHunks(1, sectorsPerHunk, lba => payloads[lba], headerSize: 0);
        var tracks = new[] { CreateTrack(1, Track.ETrackType.Audio, 2, sectorSize: audioSectorSize) };

        using var reader = new ChdDataReader(
            "test.chd",
            DiskImage.ReadMode.TreatAudioTracksAsData,
            sectorsPerHunk * ChdSectorSize,
            tracks,
            CreateHunkReader(hunks));

        Assert.True(reader.Seek(0));

        var part1 = new byte[100];
        var part2 = new byte[audioSectorSize - 100 + 250];
        Assert.True(reader.Read(part1));
        Assert.True(reader.Read(part2));

        var expected = payloads[0].Concat(payloads[1]).ToArray();
        Assert.Equal(expected[..100], part1);
        Assert.Equal(expected[100..(100 + part2.Length)], part2);
    }

    [Fact]
    public void Read_EmptyTrackList_ReturnsFalseWithoutThrowing()
    {
        using var reader = new ChdDataReader(
            "empty.chd",
            DiskImage.ReadMode.SkipAudioTracks,
            ChdSectorSize,
            [],
            (_, _) => true);

        Assert.False(reader.OpenFirstTrack());
        Assert.False(reader.OpenNextTrack());
        Assert.False(reader.Read(new byte[16]));
    }

    [Fact]
    public void OpenNextTrack_IteratingPastFinalTrack_ReturnsFalseWithoutThrowing()
    {
        var tracks = new[]
        {
            CreateTrack(1, Track.ETrackType.Mode1, 2),
            CreateTrack(2, Track.ETrackType.Mode1, 3)
        };

        using var reader = new ChdDataReader(
            "test.chd",
            DiskImage.ReadMode.SkipAudioTracks,
            ChdSectorSize,
            tracks,
            (_, _) => true);

        Assert.True(reader.OpenFirstTrack());
        Assert.True(reader.OpenNextTrack());
        Assert.False(reader.OpenNextTrack());
        // Calling again past the end must remain safe and return false.
        Assert.False(reader.OpenNextTrack());
    }

    [Fact]
    public void TrackSelection_SkipAudioTracks_SkipsAudioAndAdvancesTrackOffset()
    {
        const int sectorsPerHunk = 1;
        var payloads = Enumerable.Range(0, 6).Select(lba => BuildDeterministicPayload(lba, 2048)).ToArray();
        var hunks = BuildHunks(6, sectorsPerHunk, lba => payloads[lba], headerSize: 16);
        var tracks = new[]
        {
            CreateTrack(1, Track.ETrackType.Audio, 2),
            CreateTrack(2, Track.ETrackType.Mode1, 2),
            CreateTrack(3, Track.ETrackType.Audio, 1),
            CreateTrack(4, Track.ETrackType.Mode1, 1)
        };

        using var reader = new ChdDataReader(
            "test.chd",
            DiskImage.ReadMode.SkipAudioTracks,
            sectorsPerHunk * ChdSectorSize,
            tracks,
            CreateHunkReader(hunks));

        // Constructor opened first non-audio track (track 2, offset 2).
        var buffer = new byte[16];
        Assert.True(reader.SeekRelative(0));
        Assert.True(reader.Read(buffer));
        Assert.Equal(payloads[2][..16], buffer);

        // Next non-audio track is track 4 (offset 2 + 2 + 1 = 5).
        Assert.True(reader.OpenNextTrack());
        Assert.True(reader.SeekRelative(0));
        Assert.True(reader.Read(buffer));
        Assert.Equal(payloads[5][..16], buffer);

        Assert.False(reader.OpenNextTrack());
        Assert.False(reader.Read(buffer));
    }

    [Fact]
    public void TrackSelection_TreatAudioTracksAsData_VisitsAllTracksInOrder()
    {
        const int sectorsPerHunk = 1;
        var payloads = Enumerable.Range(0, 5).Select(lba => BuildDeterministicPayload(lba, 2048)).ToArray();
        var hunks = BuildHunks(5, sectorsPerHunk, lba => payloads[lba], headerSize: 0);
        var tracks = new[]
        {
            CreateTrack(1, Track.ETrackType.Audio, 2, sectorSize: 2048),
            CreateTrack(2, Track.ETrackType.Audio, 1, sectorSize: 2048),
            CreateTrack(3, Track.ETrackType.Audio, 2, sectorSize: 2048)
        };

        using var reader = new ChdDataReader(
            "test.chd",
            DiskImage.ReadMode.TreatAudioTracksAsData,
            sectorsPerHunk * ChdSectorSize,
            tracks,
            CreateHunkReader(hunks));

        var buffer = new byte[16];

        // Track 1 (offset 0)
        Assert.True(reader.SeekRelative(0));
        Assert.True(reader.Read(buffer));
        Assert.Equal(payloads[0][..16], buffer);

        // Track 2 (offset 2)
        Assert.True(reader.OpenNextTrack());
        Assert.True(reader.SeekRelative(0));
        Assert.True(reader.Read(buffer));
        Assert.Equal(payloads[2][..16], buffer);

        // Track 3 (offset 3)
        Assert.True(reader.OpenNextTrack());
        Assert.True(reader.SeekRelative(0));
        Assert.True(reader.Read(buffer));
        Assert.Equal(payloads[3][..16], buffer);

        Assert.False(reader.OpenNextTrack());
    }

    [Theory]
    [InlineData(2048u, 1_572_864u, 3_221_225_472L)] // 3 GiB (overflows signed int)
    [InlineData(2048u, 2_295_104u, 4_700_372_992L)] // ~4.7 GB DVD-5 (overflows uint32)
    [InlineData(2048u, 4_173_824u, 8_547_991_552L)] // ~8.5 GB DVD-9
    public void CreateDvdTrack_LargeDvd_DoesNotOverflowTrackSize(uint hunkBytes, uint totalHunks, long expectedSize)
    {
        var track = LibChdAccess.CreateDvdTrack(hunkBytes, totalHunks);

        Assert.Equal(0, track.TrackNr);
        Assert.Equal(Track.ETrackType.Mode1, track.TrackType);
        Assert.Equal(expectedSize, track.TrackSize);
        Assert.Equal((int)hunkBytes, track.SectorSize);
        Assert.Equal(1u, track.SessionNr);
    }
}