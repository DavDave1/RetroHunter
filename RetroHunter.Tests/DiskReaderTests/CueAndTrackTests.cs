using DiskReader;
using DiskReader.BinCue;

namespace RetroHunter.Tests.DiskReaderTests;

public class CueAndTrackTests : IDisposable
{
    private readonly string _tempDir;

    public CueAndTrackTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"RetroHunterCueTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    private string WriteBinFile(string fileName, int size = 0)
    {
        var path = Path.Combine(_tempDir, fileName);
        File.WriteAllBytes(path, size > 0 ? new byte[size] : []);
        return path;
    }

    private string WriteDataTrackBin(string fileName, int sectorSize, uint pregapSectors, uint headerMm, uint headerSs, uint headerFf)
    {
        var volumeHeaderSector = 16u + pregapSectors;
        var totalBytes = checked((int)((volumeHeaderSector + 1) * sectorSize));
        var data = new byte[totalBytes];

        var headerOffset = (int)(volumeHeaderSector * sectorSize);
        data[headerOffset + 12] = ToBcd(headerMm);
        data[headerOffset + 13] = ToBcd(headerSs);
        data[headerOffset + 14] = ToBcd(headerFf);

        var path = Path.Combine(_tempDir, fileName);
        File.WriteAllBytes(path, data);
        return path;
    }

    private string WriteCueFile(string fileName, string content)
    {
        var path = Path.Combine(_tempDir, fileName);
        File.WriteAllText(path, content);
        return path;
    }

    private static byte ToBcd(uint value) => (byte)(((value / 10) << 4) | (value % 10));

    [Theory]
    [InlineData(TrackMode.Mode1, 2352, 16, 2048)]
    [InlineData(TrackMode.Mode1Raw, 2352, 16, 2048)]
    [InlineData(TrackMode.Mode2, 2352, 24, 2048)]
    [InlineData(TrackMode.Mode2Raw, 2352, 24, 2048)]
    [InlineData(TrackMode.Mode2Form1, 2352, 24, 2048)]
    [InlineData(TrackMode.Mode2Form2, 2352, 24, 2324)]
    [InlineData(TrackMode.Mode2FormMix, 2352, 24, 2048)]
    [InlineData(TrackMode.Audio, 2352, 0, 2352)]
    public void DiscTrack_AllTrackModes_MapHeaderAndUserDataSizesWithoutThrowing(
        TrackMode mode,
        int sectorSize,
        int expectedHeaderSize,
        int expectedUserDataSize)
    {
        Assert.Equal(expectedHeaderSize, DiscTrack.GetSectorHeaderSize(mode));
        Assert.Equal(expectedUserDataSize, DiscTrack.GetUserDataSize(mode, sectorSize));
    }

    [Fact]
    public void DiscTrack_AllEnumValues_AreMapped()
    {
        foreach (var mode in Enum.GetValues<TrackMode>())
        {
            var headerSize = DiscTrack.GetSectorHeaderSize(mode);
            var userDataSize = DiscTrack.GetUserDataSize(mode, 2352);

            Assert.True(headerSize >= 0);
            Assert.True(userDataSize > 0);
        }
    }

    [Fact]
    public void DiscTrack_CookedMode1_2048_HasZeroHeaderSize()
    {
        Assert.Equal(0, DiscTrack.GetSectorHeaderSize(TrackMode.Mode1, 2048));
        Assert.Equal(2048, DiscTrack.GetUserDataSize(TrackMode.Mode1, 2048));
    }

    [Fact]
    public void BinCueDataReader_LivesInBinCueNamespace()
    {
        Assert.Equal("DiskReader.BinCue", typeof(BinCueDataReader).Namespace);
    }

    [Theory]
    [InlineData(0u, 0u, 0u, 0u)]
    [InlineData(0u, 2u, 0u, 150u)]
    [InlineData(1u, 0u, 0u, 4500u)]
    [InlineData(1u, 2u, 3u, 4653u)]
    [InlineData(2u, 30u, 45u, 11295u)]
    [InlineData(10u, 15u, 74u, 46199u)]
    public void TrackIndex_SectorsOffset_CalculatesMsfCorrectly(uint mm, uint ss, uint ff, uint expected)
    {
        var index = new Track.TrackIndex
        {
            nr = 1,
            mm = mm,
            ss = ss,
            ff = ff
        };

        Assert.Equal(expected, index.SectorsOffset);
    }

    [Fact]
    public void Track_TrackSize_SupportsValuesLargerThanIntMaxValue()
    {
        const long largeTrackSize = (long)int.MaxValue + 1024L;
        var track = new Track { TrackSize = largeTrackSize };

        Assert.Equal(largeTrackSize, track.TrackSize);
    }

    [Fact]
    public void Cue_ParsesBlankLinesTabsMultipleSpacesAndQuotedAndUnquotedFiles()
    {
        var dataBin = WriteDataTrackBin("Game Disc (USA).bin", 2352, 0, 0, 2, 16);
        var audioBin = WriteBinFile("audio_track.bin", 2352);

        var cueContent =
            "\r\n" +
            "   \t  \r\n" +
            "FILE\t\"Game Disc (USA).bin\"\t\tBINARY\r\n" +
            "\r\n" +
            "\t  TRACK   01\t\tMODE2/2352  \r\n" +
            "   \r\n" +
            "\tINDEX\t  01   00:00:00\r\n" +
            "\t\r\n" +
            "FILE   audio_track.bin   BINARY\r\n" +
            "  TRACK\t02\tAUDIO\r\n" +
            "    INDEX   00\t00:00:00\r\n" +
            "   \t  \r\n" +
            "    INDEX   01   01:02:03\r\n" +
            "\r\n";

        var cuePath = WriteCueFile("whitespace.cue", cueContent);

        var cue = new Cue(cuePath, DiscReadMode.TreatAudioTracksAsData);

        Assert.Equal(2, cue.Tracks.Count);

        var track1 = cue.Tracks[0];
        Assert.Equal("Game Disc (USA).bin", track1.FilePath);
        Assert.Equal(1, track1.TrackNr);
        Assert.Equal(TrackMode.Mode2, track1.TrackType);
        Assert.Equal(2352, track1.SectorSize);
        Assert.Equal(new FileInfo(dataBin).Length, track1.TrackSize);
        Assert.Equal(0u, track1.PregapSectors);
        Assert.Equal(0u, track1.FileSectorOffset);

        var track2 = cue.Tracks[1];
        Assert.Equal("audio_track.bin", track2.FilePath);
        Assert.Equal(2, track2.TrackNr);
        Assert.Equal(TrackMode.Audio, track2.TrackType);
        Assert.Equal(2352, track2.SectorSize);
        Assert.Equal(new FileInfo(audioBin).Length, track2.TrackSize);
        Assert.Equal(2, track2.Indices.Count);
        Assert.Equal(4653u, track2.Indices[1].SectorsOffset);
        Assert.Equal(4653u, track2.PregapSectors);
    }

    [Fact]
    public void Cue_ParsesMultiSessionMultiTrackAndResolvesPathsWithPathCombine()
    {
        var session1Data = WriteDataTrackBin("s1_data.bin", 2048, 0, 0, 2, 16);
        var session1Audio = WriteBinFile("s1_audio.bin");
        var session2Data = WriteDataTrackBin("s2_data.bin", 2352, 150, 0, 4, 16);

        var cueContent = """
            REM	SESSION	01
            FILE "s1_data.bin" BINARY
              TRACK 01 MODE1/2048
                INDEX 01 00:00:00

            FILE s1_audio.bin BINARY
              TRACK 02 AUDIO
                INDEX 01 00:02:00

            REM   SESSION   02
            FILE "s2_data.bin" BINARY
              TRACK 03 MODE2/2352
                INDEX 00 00:00:00
                INDEX 01 00:02:00
            """;

        var cuePath = WriteCueFile("multisession.cue", cueContent);
        var cue = new Cue(cuePath, DiscReadMode.SkipAudioTracks);

        Assert.Equal(3, cue.Tracks.Count);
        Assert.Equal(1u, cue.Tracks[0].SessionNr);
        Assert.Equal(1u, cue.Tracks[1].SessionNr);
        Assert.Equal(2u, cue.Tracks[2].SessionNr);
        Assert.Equal(TrackMode.Mode1, cue.Tracks[0].TrackType);
        Assert.Equal(2048, cue.Tracks[0].SectorSize);
        Assert.Equal(0, cue.Tracks[0].SectorHeaderSize);
        Assert.Equal(150u, cue.Tracks[2].PregapSectors);
        Assert.Equal(150u, cue.Tracks[2].FileSectorOffset);

        Assert.True(cue.SelectFirstTrack(1));
        Assert.Equal(1, cue.CurrentTrack().TrackNr);
        Assert.False(cue.SelectNextTrack(1));

        Assert.True(cue.SelectFirstTrack(2));
        Assert.Equal(3, cue.CurrentTrack().TrackNr);
        Assert.False(cue.SelectNextTrack(2));

        var expectedFiles = new List<string>
        {
            Path.GetFullPath(cuePath),
            Path.Combine(_tempDir, "s1_data.bin"),
            Path.Combine(_tempDir, "s1_audio.bin"),
            Path.Combine(_tempDir, "s2_data.bin")
        };

        Assert.Equal(expectedFiles, cue.GetAllFiles());
        Assert.True(File.Exists(session1Data));
        Assert.True(File.Exists(session1Audio));
        Assert.True(File.Exists(session2Data));
    }

    [Theory]
    [InlineData("FILE\n  TRACK 01 AUDIO\n    INDEX 01 00:00:00\n")]
    [InlineData("FILE \"\" BINARY\n  TRACK 01 AUDIO\n    INDEX 01 00:00:00\n")]
    [InlineData("FILE \"unterminated.bin BINARY\n  TRACK 01 AUDIO\n    INDEX 01 00:00:00\n")]
    public void Cue_InvalidFileLine_ThrowsDiskReaderException(string cueContent)
    {
        var cuePath = WriteCueFile("invalid.cue", cueContent);

        Assert.Throws<DiskReaderException>(() => new Cue(cuePath, DiscReadMode.TreatAudioTracksAsData));
    }
}