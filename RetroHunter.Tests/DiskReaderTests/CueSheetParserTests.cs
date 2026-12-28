using DiskReader;
using DiskReader.BinCue;

namespace RetroHunter.Tests.DiskReaderTests;

public class CueSheetParserTests
{
    private static byte ToBcd(uint value) => (byte)(((value / 10) << 4) | (value % 10));

    private static byte[] BuildBcdTrackData(int sectorSize, uint pregapSectors, uint mm, uint ss, uint ff)
    {
        var volumeHeaderSector = 16u + pregapSectors;
        var data = new byte[(volumeHeaderSector + 1) * sectorSize];
        var headerOffset = (int)(volumeHeaderSector * sectorSize);
        data[headerOffset + 12] = ToBcd(mm);
        data[headerOffset + 13] = ToBcd(ss);
        data[headerOffset + 14] = ToBcd(ff);
        return data;
    }

    [Fact]
    public void Parse_MultiSessionAudioAndDataModes_CatalogFlagsComments_WhitespaceAndCrlf()
    {
        const string cueContent =
            "\r\n" +
            "CATALOG 1234567890123\r\n" +
            "REM COMMENT TO IGNORE\r\n" +
            "REM   SESSION   01\r\n" +
            "FILE \"Game Disc (USA).bin\" BINARY\r\n" +
            "  TRACK 01 MODE1/2048\r\n" +
            "    FLAGS DCP\r\n" +
            "    INDEX 01 00:00:00\r\n" +
            "\r\n" +
            "FILE\taudio_track.bin\tBINARY\r\n" +
            "\tTRACK\t02\tAUDIO\r\n" +
            "\t\tFLAGS PRE\r\n" +
            "\t\tINDEX 00 00:00:00\r\n" +
            "\t\tINDEX 01 00:02:00\r\n" +
            "\r\n" +
            "REM SESSION 02\r\n" +
            "FILE \"Session 2.bin\" BINARY\r\n" +
            "  TRACK 03 MODE2/2352\r\n" +
            "    INDEX 00 00:00:00\r\n" +
            "    INDEX 01 00:02:30\r\n" +
            "FILE raw_mode1.bin BINARY\r\n" +
            "  TRACK 04 MODE1/2352\r\n" +
            "    INDEX 01 01:00:00\r\n";

        using var reader = new StringReader(cueContent);
        var tracks = CueSheetParser.Parse(reader);

        Assert.Equal(4, tracks.Count);

        Assert.Equal("Game Disc (USA).bin", tracks[0].FilePath);
        Assert.Equal(1u, tracks[0].SessionNr);
        Assert.Equal(1, tracks[0].TrackNr);
        Assert.Equal(TrackMode.Mode1, tracks[0].TrackType);
        Assert.Equal(2048, tracks[0].SectorSize);
        Assert.Equal(0, tracks[0].SectorHeaderSize);
        Assert.Equal(2048, tracks[0].UserDataSize);
        Assert.Equal(0u, tracks[0].PregapSectors);

        Assert.Equal("audio_track.bin", tracks[1].FilePath);
        Assert.Equal(1u, tracks[1].SessionNr);
        Assert.Equal(2, tracks[1].TrackNr);
        Assert.Equal(TrackMode.Audio, tracks[1].TrackType);
        Assert.Equal(2352, tracks[1].SectorSize);
        Assert.Equal(0, tracks[1].SectorHeaderSize);
        Assert.Equal(2352, tracks[1].UserDataSize);
        Assert.Equal(2, tracks[1].Indices.Count);
        Assert.Equal(150u, tracks[1].PregapSectors);

        Assert.Equal("Session 2.bin", tracks[2].FilePath);
        Assert.Equal(2u, tracks[2].SessionNr);
        Assert.Equal(3, tracks[2].TrackNr);
        Assert.Equal(TrackMode.Mode2, tracks[2].TrackType);
        Assert.Equal(2352, tracks[2].SectorSize);
        Assert.Equal(24, tracks[2].SectorHeaderSize);
        Assert.Equal(2048, tracks[2].UserDataSize);
        Assert.Equal(180u, tracks[2].PregapSectors);

        Assert.Equal("raw_mode1.bin", tracks[3].FilePath);
        Assert.Equal(2u, tracks[3].SessionNr);
        Assert.Equal(4, tracks[3].TrackNr);
        Assert.Equal(TrackMode.Mode1, tracks[3].TrackType);
        Assert.Equal(2352, tracks[3].SectorSize);
        Assert.Equal(16, tracks[3].SectorHeaderSize);
        Assert.Equal(2048, tracks[3].UserDataSize);
        Assert.Equal(4500u, tracks[3].PregapSectors);
    }

    [Fact]
    public void Parse_EmptyOrCommentsOnly_ReturnsEmptyList()
    {
        using var reader = new StringReader("\r\n   \t  \nREM nothing here\nCATALOG 0000\n");
        Assert.Empty(CueSheetParser.Parse(reader));
    }

    [Theory]
    [InlineData("TRACK 01 AUDIO\n")]
    [InlineData("FILE\n  TRACK 01 AUDIO\n    INDEX 01 00:00:00\n")]
    [InlineData("FILE \"\" BINARY\n  TRACK 01 AUDIO\n    INDEX 01 00:00:00\n")]
    [InlineData("FILE \"unterminated.bin BINARY\n  TRACK 01 AUDIO\n    INDEX 01 00:00:00\n")]
    [InlineData("FILE a.bin BINARY\n  TRACK 01 MODE3/2352\n    INDEX 01 00:00:00\n")]
    [InlineData("FILE a.bin BINARY\n  TRACK 01 MODE1\n    INDEX 01 00:00:00\n")]
    [InlineData("FILE a.bin BINARY\n  TRACK 01 MODE2/0\n    INDEX 01 00:00:00\n")]
    [InlineData("FILE a.bin BINARY\n  TRACK 01 MODE2/abc\n    INDEX 01 00:00:00\n")]
    [InlineData("FILE a.bin BINARY\n  TRACK abc AUDIO\n    INDEX 01 00:00:00\n")]
    [InlineData("FILE a.bin BINARY\n  TRACK 01\n")]
    [InlineData("FILE a.bin BINARY\n  TRACK 01 AUDIO\n    INDEX 01\n")]
    [InlineData("FILE a.bin BINARY\n  TRACK 01 AUDIO\n    INDEX 01 00:00\n")]
    [InlineData("FILE a.bin BINARY\n  TRACK 01 AUDIO\n    INDEX 01 aa:00:00\n")]
    [InlineData("REM SESSION abc\n")]
    public void Parse_MalformedDirectives_ThrowsDiskReaderException(string cueContent)
    {
        using var reader = new StringReader(cueContent);
        Assert.Throws<DiskReaderException>(() => CueSheetParser.Parse(reader));
    }

    [Fact]
    public void ReadBcdSectorOffset_Mode1RawAndMode2_ComputesExpectedOffset()
    {
        // MSF 00:04:16 = (4 * 75) + 16 = 316 -> 316 - 150 - 16 = 150
        var mode1Track = new Track
        {
            TrackType = TrackMode.Mode1,
            SectorSize = 2352,
            Indices = [new Track.TrackIndex { nr = 1, mm = 0, ss = 2, ff = 0 }] // 150 pregap
        };
        using var mode1Stream = new MemoryStream(BuildBcdTrackData(2352, 150, 0, 4, 16), writable: false);
        Assert.Equal(150u, CueSheetParser.ReadBcdSectorOffset(mode1Stream, mode1Track));

        // MSF 00:02:16 = 166 -> 166 - 150 - 16 = 0
        var mode2Track = new Track
        {
            TrackType = TrackMode.Mode2,
            SectorSize = 2352
        };
        using var mode2Stream = new MemoryStream(BuildBcdTrackData(2352, 0, 0, 2, 16), writable: false);
        Assert.Equal(0u, CueSheetParser.ReadBcdSectorOffset(mode2Stream, mode2Track));
    }

    [Fact]
    public void ReadBcdSectorOffset_ZeroHeaderSize_ReturnsZeroWithoutReading()
    {
        var cookedTrack = new Track { TrackType = TrackMode.Mode1, SectorSize = 2048 };
        var audioTrack = new Track { TrackType = TrackMode.Audio, SectorSize = 2352 };

        using var empty = new MemoryStream();
        Assert.Equal(0u, CueSheetParser.ReadBcdSectorOffset(empty, cookedTrack));
        Assert.Equal(0u, CueSheetParser.ReadBcdSectorOffset(empty, audioTrack));
    }

    [Fact]
    public void ReadBcdSectorOffset_TruncatedStream_ThrowsEndOfStreamException()
    {
        var track = new Track { TrackType = TrackMode.Mode1, SectorSize = 2352 };
        using var shortStream = new MemoryStream(new byte[100]);

        Assert.Throws<EndOfStreamException>(() => CueSheetParser.ReadBcdSectorOffset(shortStream, track));
    }

    [Fact]
    public void Cue_InMemoryConstructor_ResolvesSizesOffsetsAndOpenTrack()
    {
        var dataBytes = BuildBcdTrackData(2352, 0, 0, 2, 16);
        var audioBytes = new byte[2352 * 4];
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["data.bin"] = dataBytes,
            ["audio.bin"] = audioBytes
        };

        const string cueContent = """
            FILE "data.bin" BINARY
              TRACK 01 MODE2/2352
                INDEX 01 00:00:00
            FILE "audio.bin" BINARY
              TRACK 02 AUDIO
                INDEX 01 00:00:00
            """;

        var cuePath = Path.Combine(Path.GetTempPath(), "virtual_disc.cue");
        using var reader = new StringReader(cueContent);
        var cue = new Cue(reader, cuePath, DiscReadMode.SkipAudioTracks, path =>
            new MemoryStream(files[Path.GetFileName(path)], writable: false));

        Assert.Equal(2, cue.Tracks.Count);
        Assert.Equal(dataBytes.Length, cue.Tracks[0].TrackSize);
        Assert.Equal(0u, cue.Tracks[0].FileSectorOffset);
        Assert.Equal(audioBytes.Length, cue.Tracks[1].TrackSize);

        Assert.True(cue.SelectFirstTrack(1));
        Assert.Equal(1, cue.CurrentTrack().TrackNr);
        using (var trackStream = cue.OpenTrack())
        {
            Assert.Equal(dataBytes.Length, trackStream.Length);
        }

        Assert.False(cue.SelectNextTrack(1));
    }
}
