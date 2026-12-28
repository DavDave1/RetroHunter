using DiskReader;
using DiskReader.BinCue;

namespace RetroHunter.Tests.DiskReaderTests;

public class BinCueDataReaderTests
{
    private static readonly string VirtualCuePath = Path.Combine(Path.GetTempPath(), "inmemory_test.cue");

    private static byte ToBcd(uint value) => (byte)(((value / 10) << 4) | (value % 10));

    private static byte[] BuildTrackBytes(int sectorCount, int sectorSize, int headerSize, uint pregapSectors = 0,
        uint bcdMm = 0, uint bcdSs = 2, uint bcdFf = 16, byte seed = 0)
    {
        var data = new byte[sectorCount * sectorSize];
        for (var s = 0; s < sectorCount; s++)
        {
            var offset = s * sectorSize;
            Array.Fill(data, (byte)0xAA, offset, headerSize);
            var payloadSize = Math.Min(2048, sectorSize - headerSize);
            if (headerSize == 0) payloadSize = sectorSize;
            for (var i = 0; i < payloadSize; i++)
                data[offset + headerSize + i] = (byte)((seed + s * 31 + i * 7) & 0xFF);
        }

        if (headerSize > 0 && sectorCount > 16 + pregapSectors)
        {
            var pvdOffset = (int)((16 + pregapSectors) * sectorSize);
            data[pvdOffset + 12] = ToBcd(bcdMm);
            data[pvdOffset + 13] = ToBcd(bcdSs);
            data[pvdOffset + 14] = ToBcd(bcdFf);
        }

        return data;
    }

    private static Cue CreateInMemoryCue(string cueContent, DiscReadMode readMode, Dictionary<string, byte[]> files)
    {
        using var textReader = new StringReader(cueContent);
        return new Cue(textReader, VirtualCuePath, readMode, path =>
            new MemoryStream(files[Path.GetFileName(path)], writable: false));
    }

    private static TrackingMemoryStream OpenTracked(Dictionary<string, byte[]> files, string path,
        List<TrackingMemoryStream> opened)
    {
        var stream = new TrackingMemoryStream(files[Path.GetFileName(path)]);
        opened.Add(stream);
        return stream;
    }

    [Fact]
    public void SingleTrack_CookedMode1_ReadSectorAndReadDataAndCrossSectorAndBounds()
    {
        var data = BuildTrackBytes(4, 2048, headerSize: 0, seed: 11);
        var files = new Dictionary<string, byte[]> { ["track1.bin"] = data };
        const string cueText = """
            FILE "track1.bin" BINARY
              TRACK 01 MODE1/2048
                INDEX 01 00:00:00
            """;

        var cue = CreateInMemoryCue(cueText, DiscReadMode.SkipAudioTracks, files);
        var opened = new List<TrackingMemoryStream>();
        using var reader = new BinCueDataReader(cue, DiscReadMode.SkipAudioTracks, p => OpenTracked(files, p, opened));

        Assert.Single(reader.Tracks);
        Assert.Equal([VirtualCuePath, Path.Combine(Path.GetTempPath(), "track1.bin")], reader.GetAllTrackFiles());

        // Empty buffer succeeds
        Assert.True(reader.ReadSector(0, 0, []));
        Assert.True(reader.ReadData(0, 0, []));

        // ReadSector returns exact sector
        var sector1 = new byte[2048];
        Assert.True(reader.ReadSector(0, 1, sector1));
        Assert.Equal(data[2048..4096], sector1);

        // ReadSector rejects buffer larger than sector size
        Assert.False(reader.ReadSector(0, 0, new byte[2049]));

        // Cross-sector ReadData spans sectors 1..3
        var span = new byte[2048 * 2 + 128];
        Assert.True(reader.ReadData(0, 1, span));
        Assert.Equal(data[2048..(2048 + span.Length)], span);

        // Out-of-range track / LBA
        Assert.False(reader.ReadSector(1, 0, new byte[16]));
        Assert.False(reader.ReadData(1, 0, new byte[16]));
        Assert.False(reader.ReadSector(0, 4, new byte[16]));
        Assert.False(reader.ReadData(0, 4, new byte[16]));
        Assert.False(reader.ReadData(0, 3, new byte[2049]));

        // Dispose releases stream and rejects subsequent reads
        reader.Dispose();
        reader.Dispose();
        Assert.Equal(1, opened[0].DisposeCount);
        Assert.False(reader.ReadSector(0, 0, new byte[16]));
        Assert.False(reader.ReadData(0, 0, new byte[16]));
    }

    [Theory]
    [InlineData(TrackMode.Mode1, 2352, 16, "MODE1/2352")]
    [InlineData(TrackMode.Mode2, 2352, 24, "MODE2/2352")]
    public void RawDataTrack_WithPregap_ReadSectorIncludesHeaderAndReadDataStripsHeader(
        TrackMode expectedMode,
        int sectorSize,
        int headerSize,
        string modeToken)
    {
        const uint pregap = 2;
        var data = BuildTrackBytes(20, sectorSize, headerSize, pregapSectors: pregap, bcdMm: 0, bcdSs: 2, bcdFf: 16,
            seed: 5);
        var files = new Dictionary<string, byte[]> { ["raw.bin"] = data };
        var cueText = $"""
            FILE "raw.bin" BINARY
              TRACK 01 {modeToken}
                INDEX 01 00:00:02
            """;

        var cue = CreateInMemoryCue(cueText, DiscReadMode.SkipAudioTracks, files);
        var opened = new List<TrackingMemoryStream>();
        using var reader = new BinCueDataReader(cue, DiscReadMode.SkipAudioTracks, p => OpenTracked(files, p, opened));

        Assert.Equal(expectedMode, reader.Tracks[0].Mode);
        Assert.Equal(18u, reader.Tracks[0].FrameCount);

        // relativeLba 0 corresponds to sector 2 (after pregap=2)
        var raw = new byte[sectorSize];
        Assert.True(reader.ReadSector(0, 0, raw));
        Assert.All(raw[..headerSize], b => Assert.Equal(0xAA, b));
        Assert.Equal(data[(2 * sectorSize)..(3 * sectorSize)], raw);

        // Cross-sector ReadData strips header from each sector
        var userData = new byte[2048 + 300];
        Assert.True(reader.ReadData(0, 0, userData));
        var expected = data[(2 * sectorSize + headerSize)..(2 * sectorSize + headerSize + 2048)]
            .Concat(data[(3 * sectorSize + headerSize)..(3 * sectorSize + headerSize + 300)])
            .ToArray();
        Assert.Equal(expected, userData);
    }

    [Fact]
    public void MultiTrack_MultiFileAndSharedBin_SkipVsTreatAudioAndDeduplicatesOpenStreams()
    {
        var data1 = BuildTrackBytes(3, 2048, 0, seed: 1);
        var audio = BuildTrackBytes(3, 2352, 0, seed: 77);
        var files = new Dictionary<string, byte[]>
        {
            ["shared.bin"] = data1,
            ["audio.bin"] = audio
        };

        const string cueText = """
            FILE "shared.bin" BINARY
              TRACK 01 MODE1/2048
                INDEX 01 00:00:00
            FILE "shared.bin" BINARY
              TRACK 02 MODE1/2048
                INDEX 01 00:00:01
            FILE "audio.bin" BINARY
              TRACK 03 AUDIO
                INDEX 01 00:00:00
            """;

        // SkipAudioTracks: exposes tracks 1 and 2, shares single stream for shared.bin
        var skipCue = CreateInMemoryCue(cueText, DiscReadMode.SkipAudioTracks, files);
        var skipOpened = new List<TrackingMemoryStream>();
        using (var reader = new BinCueDataReader(skipCue, DiscReadMode.SkipAudioTracks,
                   p => OpenTracked(files, p, skipOpened)))
        {
            Assert.Equal(2, reader.Tracks.Count);
            Assert.Single(skipOpened); // shared.bin opened only once!

            var buf = new byte[16];
            Assert.True(reader.ReadData(0, 0, buf));
            Assert.Equal(data1[..16], buf);

            // Track 2 has pregap=1 so relativeLba 0 reads sector 1
            Assert.True(reader.ReadData(1, 0, buf));
            Assert.Equal(data1[2048..(2048 + 16)], buf);
        }

        Assert.Equal(1, skipOpened[0].DisposeCount);

        // TreatAudioTracksAsData: exposes all 3 tracks, opens shared.bin + audio.bin
        var treatCue = CreateInMemoryCue(cueText, DiscReadMode.TreatAudioTracksAsData, files);
        var treatOpened = new List<TrackingMemoryStream>();
        using (var reader = new BinCueDataReader(treatCue, DiscReadMode.TreatAudioTracksAsData,
                   p => OpenTracked(files, p, treatOpened)))
        {
            Assert.Equal(3, reader.Tracks.Count);
            Assert.Equal(2, treatOpened.Count);

            var audioBuf = new byte[2352];
            Assert.True(reader.ReadData(2, 1, audioBuf));
            Assert.Equal(audio[2352..(2352 * 2)], audioBuf);
        }

        Assert.All(treatOpened, s => Assert.Equal(1, s.DisposeCount));
    }

    [Fact]
    public void Constructor_AudioOnlyWithSkipAudioTracksOrEmptyCue_ThrowsUnsupportedFormatException()
    {
        var files = new Dictionary<string, byte[]> { ["audio.bin"] = new byte[2352 * 2] };
        const string audioOnlyCue = """
            FILE "audio.bin" BINARY
              TRACK 01 AUDIO
                INDEX 01 00:00:00
            """;

        var cue = CreateInMemoryCue(audioOnlyCue, DiscReadMode.SkipAudioTracks, files);
        var opened = new List<TrackingMemoryStream>();
        Assert.Throws<UnsupportedFormatException>(() =>
            new BinCueDataReader(cue, DiscReadMode.SkipAudioTracks, p => OpenTracked(files, p, opened)));
        Assert.Empty(opened);

        var emptyCue = CreateInMemoryCue("", DiscReadMode.TreatAudioTracksAsData, files);
        Assert.Throws<UnsupportedFormatException>(() =>
            new BinCueDataReader(emptyCue, DiscReadMode.TreatAudioTracksAsData, p => OpenTracked(files, p, opened)));
    }

    [Fact]
    public void Constructor_SecondStreamOpenThrows_DisposesPreviouslyOpenedStreams()
    {
        var files = new Dictionary<string, byte[]>
        {
            ["t1.bin"] = new byte[2048],
            ["t2.bin"] = new byte[2048]
        };
        const string cueText = """
            FILE "t1.bin" BINARY
              TRACK 01 MODE1/2048
                INDEX 01 00:00:00
            FILE "t2.bin" BINARY
              TRACK 02 MODE1/2048
                INDEX 01 00:00:00
            """;

        var cue = CreateInMemoryCue(cueText, DiscReadMode.SkipAudioTracks, files);
        TrackingMemoryStream? firstStream = null;
        var callCount = 0;

        Assert.Throws<IOException>(() => new BinCueDataReader(cue, DiscReadMode.SkipAudioTracks, path =>
        {
            callCount++;
            if (callCount == 1)
            {
                firstStream = new TrackingMemoryStream(files[Path.GetFileName(path)]);
                return firstStream;
            }

            throw new IOException("Simulated open failure");
        }));

        Assert.NotNull(firstStream);
        Assert.Equal(1, firstStream.DisposeCount);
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
}
