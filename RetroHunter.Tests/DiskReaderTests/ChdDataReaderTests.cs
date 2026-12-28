using System.Reflection;
using DiskReader;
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

    private static DiscTrack CreateTrack(
        int trackNumber,
        TrackMode mode,
        uint frameCount,
        uint startLba = 0,
        int sectorSize = ChdSectorSize,
        int? userDataSize = null,
        uint sessionNumber = 1)
    {
        return new DiscTrack
        {
            TrackNumber = trackNumber,
            Mode = mode,
            StartLba = startLba,
            FrameCount = frameCount,
            ByteLength = (long)frameCount * sectorSize,
            SectorSize = sectorSize,
            SectorHeaderSize = DiscTrack.GetSectorHeaderSize(mode, sectorSize),
            UserDataSize = userDataSize ?? DiscTrack.GetUserDataSize(mode, sectorSize),
            SessionNumber = sessionNumber
        };
    }

    [Fact]
    public void ChdNamespace_HasZeroReferencesToBinCueTypes()
    {
        var chdTypes = typeof(ChdDataReader).Assembly
            .GetTypes()
            .Where(t => t.Namespace == "DiskReader.Chd")
            .ToArray();

        Assert.NotEmpty(chdTypes);

        const BindingFlags allMembers =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static |
            BindingFlags.DeclaredOnly;

        foreach (var type in chdTypes)
        {
            var typeName = type.FullName ?? type.Name;
            AssertNotBinCue(type.BaseType, typeName);

            foreach (var iface in type.GetInterfaces())
                AssertNotBinCue(iface, typeName);

            foreach (var field in type.GetFields(allMembers))
                AssertNotBinCue(field.FieldType, $"{typeName}.{field.Name}");

            foreach (var prop in type.GetProperties(allMembers))
                AssertNotBinCue(prop.PropertyType, $"{typeName}.{prop.Name}");

            foreach (var ctor in type.GetConstructors(allMembers))
            {
                foreach (var param in ctor.GetParameters())
                    AssertNotBinCue(param.ParameterType, $"{typeName}..ctor({param.Name})");
            }

            foreach (var method in type.GetMethods(allMembers))
            {
                AssertNotBinCue(method.ReturnType, $"{typeName}.{method.Name} return");
                foreach (var param in method.GetParameters())
                    AssertNotBinCue(param.ParameterType, $"{typeName}.{method.Name}({param.Name})");
            }
        }
    }

    private static void AssertNotBinCue(Type? type, string context)
    {
        if (type == null) return;

        Assert.False(
            string.Equals(type.Namespace, "DiskReader.BinCue", StringComparison.Ordinal) ||
            (type.Namespace?.StartsWith("DiskReader.BinCue.", StringComparison.Ordinal) ?? false),
            $"CHD member '{context}' references BinCue type '{type.FullName}'.");

        if (type.IsGenericType)
        {
            foreach (var arg in type.GetGenericArguments())
                AssertNotBinCue(arg, context);
        }

        if (type.HasElementType)
            AssertNotBinCue(type.GetElementType(), context);
    }

    [Theory]
    [InlineData(TrackMode.Mode1, 16)]
    [InlineData(TrackMode.Mode2, 24)]
    public void DiscTrackStream_ConsecutiveSubSectorReads_ReturnContiguousBytes(TrackMode mode, int headerSize)
    {
        const int sectorsPerHunk = 2;
        var payloads = Enumerable.Range(0, 4).Select(lba => BuildDeterministicPayload(lba, 2048)).ToArray();
        var hunks = BuildHunks(2, sectorsPerHunk, lba => payloads[lba], headerSize);
        var tracks = new[] { CreateTrack(1, mode, 4) };

        using var reader = new ChdDataReader(
            "test.chd",
            DiscReadMode.SkipAudioTracks,
            sectorsPerHunk * ChdSectorSize,
            tracks,
            CreateHunkReader(hunks));
        using var stream = new DiscTrackStream(reader, 0);

        var first = new byte[20];
        var second = new byte[72];
        Assert.Equal(20, stream.Read(first));
        Assert.Equal(72, stream.Read(second));

        Assert.Equal(payloads[0][..20], first);
        Assert.Equal(payloads[0][20..92], second);
    }

    [Fact]
    public void DiscTrackStream_SubSectorReadsSpanningSectorAndHunkBoundaries_ReturnContiguousBytes()
    {
        const int sectorsPerHunk = 2;
        const int hunkCount = 3;
        const uint totalSectors = sectorsPerHunk * hunkCount;
        var payloads = Enumerable.Range(0, (int)totalSectors).Select(lba => BuildDeterministicPayload(lba, 2048)).ToArray();
        var hunks = BuildHunks(hunkCount, sectorsPerHunk, lba => payloads[lba], headerSize: 16);
        var tracks = new[] { CreateTrack(1, TrackMode.Mode1, totalSectors) };

        using var reader = new ChdDataReader(
            "test.chd",
            DiscReadMode.SkipAudioTracks,
            sectorsPerHunk * ChdSectorSize,
            tracks,
            CreateHunkReader(hunks));
        using var stream = new DiscTrackStream(reader, 0);

        Assert.Equal(2048, stream.Seek(2048, SeekOrigin.Begin));

        // 20 B + 72 B within sector 1 (hunk 0)
        var part1 = new byte[20];
        var part2 = new byte[72];
        // Cross from sector 1 (hunk 0) across sector 2 & 3 (hunk 1) into sector 4 (hunk 2)
        var part3 = new byte[2048 - 92 + 2048 + 2048 + 150];
        Assert.Equal(part1.Length, stream.Read(part1));
        Assert.Equal(part2.Length, stream.Read(part2));
        Assert.Equal(part3.Length, stream.Read(part3));

        var expectedStream = payloads[1].Concat(payloads[2]).Concat(payloads[3]).Concat(payloads[4]).ToArray();
        Assert.Equal(expectedStream[..20], part1);
        Assert.Equal(expectedStream[20..92], part2);
        Assert.Equal(expectedStream[92..(92 + part3.Length)], part3);
    }

    [Fact]
    public void DiscTrackStream_EndingOnExactSectorBoundary_AdvancesProperlyAndDoesNotReadPastEof()
    {
        const int sectorsPerHunk = 2;
        var payloads = Enumerable.Range(0, 2).Select(lba => BuildDeterministicPayload(lba, 2048)).ToArray();
        var hunks = BuildHunks(1, sectorsPerHunk, lba => payloads[lba], headerSize: 16);
        var requestedHunks = new List<uint>();
        var tracks = new[] { CreateTrack(1, TrackMode.Mode1, 2) };

        using var reader = new ChdDataReader(
            "test.chd",
            DiscReadMode.SkipAudioTracks,
            sectorsPerHunk * ChdSectorSize,
            tracks,
            CreateHunkReader(hunks, requestedHunks));
        using var stream = new DiscTrackStream(reader, 0);

        var head = new byte[20];
        var restOfSector0 = new byte[2048 - 20];
        var startOfSector1 = new byte[64];
        var restOfSector1 = new byte[2048 - 64];

        Assert.Equal(head.Length, stream.Read(head));
        Assert.Equal(restOfSector0.Length, stream.Read(restOfSector0));
        Assert.Equal(startOfSector1.Length, stream.Read(startOfSector1));
        Assert.Equal(restOfSector1.Length, stream.Read(restOfSector1));

        Assert.Equal(payloads[0][..20], head);
        Assert.Equal(payloads[0][20..], restOfSector0);
        Assert.Equal(payloads[1][..64], startOfSector1);
        Assert.Equal(payloads[1][64..], restOfSector1);
        // Only hunk 0 should have been requested while finishing right at EOF.
        Assert.Equal([0u], requestedHunks);

        // Reading beyond EOF returns 0 bytes cleanly.
        var beyondEof = new byte[1];
        Assert.Equal(0, stream.Read(beyondEof));
    }

    [Fact]
    public void DiscTrackStream_SeekFromBeginCurrentEnd_ReturnsExpectedBytes()
    {
        const int sectorsPerHunk = 2;
        var payloads = Enumerable.Range(0, 2).Select(lba => BuildDeterministicPayload(lba, 2048)).ToArray();
        var hunks = BuildHunks(1, sectorsPerHunk, lba => payloads[lba], headerSize: 16);
        var tracks = new[] { CreateTrack(1, TrackMode.Mode1, 2) };

        using var reader = new ChdDataReader(
            "test.chd",
            DiscReadMode.SkipAudioTracks,
            sectorsPerHunk * ChdSectorSize,
            tracks,
            CreateHunkReader(hunks));
        using var stream = new DiscTrackStream(reader, 0);

        var buf = new byte[20];
        Assert.Equal(20, stream.Read(buf));
        Assert.Equal(payloads[0][..20], buf);

        Assert.Equal(0, stream.Seek(0, SeekOrigin.Begin));
        Assert.Equal(20, stream.Read(buf));
        Assert.Equal(payloads[0][..20], buf);

        Assert.Equal(2050, stream.Seek(2030, SeekOrigin.Current));
        Assert.Equal(20, stream.Read(buf));
        Assert.Equal(payloads[1][2..22], buf);

        Assert.Equal(4076, stream.Seek(-20, SeekOrigin.End));
        Assert.Equal(20, stream.Read(buf));
        Assert.Equal(payloads[1][2028..2048], buf);
    }

    [Fact]
    public void ReadData_AudioTrack_UsesFullAudioUserDataSize()
    {
        const int sectorsPerHunk = 2;
        const int audioSectorSize = 2352;
        var payloads = Enumerable.Range(0, 2).Select(lba => BuildDeterministicPayload(lba, audioSectorSize)).ToArray();
        var hunks = BuildHunks(1, sectorsPerHunk, lba => payloads[lba], headerSize: 0);
        var tracks = new[] { CreateTrack(1, TrackMode.Audio, 2, sectorSize: ChdSectorSize, userDataSize: audioSectorSize) };

        using var reader = new ChdDataReader(
            "test.chd",
            DiscReadMode.TreatAudioTracksAsData,
            sectorsPerHunk * ChdSectorSize,
            tracks,
            CreateHunkReader(hunks));

        var full = new byte[audioSectorSize + 250];
        Assert.True(reader.ReadData(0, 0, full));

        var expected = payloads[0].Concat(payloads[1]).ToArray();
        Assert.Equal(expected[..full.Length], full);
    }

    [Fact]
    public void ReadSector_ReturnsRawSectorIncludingHeader()
    {
        const int sectorsPerHunk = 1;
        var payload = BuildDeterministicPayload(0, 2048);
        var hunks = BuildHunks(1, sectorsPerHunk, _ => payload, headerSize: 16);
        var tracks = new[] { CreateTrack(1, TrackMode.Mode1, 1) };

        using var reader = new ChdDataReader(
            "test.chd",
            DiscReadMode.SkipAudioTracks,
            sectorsPerHunk * ChdSectorSize,
            tracks,
            CreateHunkReader(hunks));

        var raw = new byte[16 + 2048];
        Assert.True(reader.ReadSector(0, 0, raw));
        Assert.All(raw[..16], b => Assert.Equal(0xEE, b));
        Assert.Equal(payload, raw[16..]);
    }

    [Fact]
    public void Read_EmptyTrackList_ReturnsFalseWithoutThrowing()
    {
        using var reader = new ChdDataReader(
            "empty.chd",
            DiscReadMode.SkipAudioTracks,
            ChdSectorSize,
            [],
            (_, _) => true);

        Assert.Empty(reader.Tracks);
        Assert.False(reader.ReadSector(0, 0, new byte[16]));
        Assert.False(reader.ReadData(0, 0, new byte[16]));
    }

    [Fact]
    public void TrackFiltering_SkipAudioTracks_ExposesOnlyDataTracksWithPreservedStartLba()
    {
        const int sectorsPerHunk = 1;
        var payloads = Enumerable.Range(0, 6).Select(lba => BuildDeterministicPayload(lba, 2048)).ToArray();
        var hunks = BuildHunks(6, sectorsPerHunk, lba => payloads[lba], headerSize: 16);
        var tracks = new[]
        {
            CreateTrack(1, TrackMode.Audio, 2, startLba: 0),
            CreateTrack(2, TrackMode.Mode1, 2, startLba: 2),
            CreateTrack(3, TrackMode.Audio, 1, startLba: 4),
            CreateTrack(4, TrackMode.Mode1, 1, startLba: 5)
        };

        using var reader = new ChdDataReader(
            "test.chd",
            DiscReadMode.SkipAudioTracks,
            sectorsPerHunk * ChdSectorSize,
            tracks,
            CreateHunkReader(hunks));

        Assert.Equal(2, reader.Tracks.Count);
        Assert.Equal(2, reader.Tracks[0].TrackNumber);
        Assert.Equal(2u, reader.Tracks[0].StartLba);
        Assert.Equal(4, reader.Tracks[1].TrackNumber);
        Assert.Equal(5u, reader.Tracks[1].StartLba);

        var buffer = new byte[16];
        Assert.True(reader.ReadData(0, 0, buffer));
        Assert.Equal(payloads[2][..16], buffer);

        Assert.True(reader.ReadData(1, 0, buffer));
        Assert.Equal(payloads[5][..16], buffer);

        // Statelessness: reading track 0 again still yields sector 2 data.
        Assert.True(reader.ReadData(0, 0, buffer));
        Assert.Equal(payloads[2][..16], buffer);

        Assert.False(reader.ReadData(2, 0, buffer));
    }

    [Fact]
    public void TrackFiltering_TreatAudioTracksAsData_ExposesAllTracksInOrder()
    {
        const int sectorsPerHunk = 1;
        var payloads = Enumerable.Range(0, 5).Select(lba => BuildDeterministicPayload(lba, 2048)).ToArray();
        var hunks = BuildHunks(5, sectorsPerHunk, lba => payloads[lba], headerSize: 0);
        var tracks = new[]
        {
            CreateTrack(1, TrackMode.Audio, 2, startLba: 0, sectorSize: 2048),
            CreateTrack(2, TrackMode.Audio, 1, startLba: 2, sectorSize: 2048),
            CreateTrack(3, TrackMode.Audio, 2, startLba: 3, sectorSize: 2048)
        };

        using var reader = new ChdDataReader(
            "test.chd",
            DiscReadMode.TreatAudioTracksAsData,
            sectorsPerHunk * ChdSectorSize,
            tracks,
            CreateHunkReader(hunks));

        Assert.Equal(3, reader.Tracks.Count);

        var buffer = new byte[16];
        Assert.True(reader.ReadData(0, 0, buffer));
        Assert.Equal(payloads[0][..16], buffer);

        Assert.True(reader.ReadData(1, 0, buffer));
        Assert.Equal(payloads[2][..16], buffer);

        Assert.True(reader.ReadData(2, 0, buffer));
        Assert.Equal(payloads[3][..16], buffer);

        Assert.False(reader.ReadData(3, 0, buffer));
    }

    [Theory]
    [InlineData(2048u, 1_572_864u, 3_221_225_472L)] // 3 GiB (overflows signed int)
    [InlineData(2048u, 2_295_104u, 4_700_372_992L)] // ~4.7 GB DVD-5 (overflows uint32)
    [InlineData(2048u, 4_173_824u, 8_547_991_552L)] // ~8.5 GB DVD-9
    public void CreateDvdTrack_LargeDvd_DoesNotOverflowByteLength(uint hunkBytes, uint totalHunks, long expectedSize)
    {
        var track = LibChdAccess.CreateDvdTrack(hunkBytes, totalHunks);

        Assert.Equal(0, track.TrackNumber);
        Assert.Equal(TrackMode.Mode1, track.Mode);
        Assert.Equal(totalHunks, track.FrameCount);
        Assert.Equal(expectedSize, track.ByteLength);
        Assert.Equal((int)hunkBytes, track.SectorSize);
        Assert.Equal(0, track.SectorHeaderSize);
        Assert.Equal(2048, track.UserDataSize);
        Assert.Equal(1u, track.SessionNumber);
    }
}