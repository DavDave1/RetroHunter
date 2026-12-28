using DiskReader;
using DiskReader.Chd;

namespace RetroHunter.Tests.DiskReaderTests;

public class ChdMetadataParserTests
{
    private const int ChdSectorSize = 2352 + 96;

    [Theory]
    [InlineData("MODE1_RAW", TrackMode.Mode1Raw, 16, 2048)]
    [InlineData("MODE1", TrackMode.Mode1, 16, 2048)]
    [InlineData("MODE2", TrackMode.Mode2, 24, 2048)]
    [InlineData("MODE2_RAW", TrackMode.Mode2Raw, 24, 2048)]
    [InlineData("MODE2_FORM1", TrackMode.Mode2Form1, 24, 2048)]
    [InlineData("MODE2_FORM2", TrackMode.Mode2Form2, 24, 2324)]
    [InlineData("MODE2_FORM_MIX", TrackMode.Mode2FormMix, 24, 2048)]
    [InlineData("AUDIO", TrackMode.Audio, 0, 2352)]
    public void ParseTrackMode_AllEightChdTypes_MapCorrectly(
        string typeToken,
        TrackMode expectedMode,
        int expectedHeaderSize,
        int expectedUserDataSize)
    {
        var mode = ChdMetadataParser.ParseTrackMode(typeToken);
        Assert.Equal(expectedMode, mode);

        var track = ChdMetadataParser.ParseTrackMetadata($"TRACK:1 TYPE:{typeToken} SUBTYPE:NONE FRAMES:10", startLba: 50);
        Assert.Equal(1, track.TrackNumber);
        Assert.Equal(1u, track.SessionNumber);
        Assert.Equal(expectedMode, track.Mode);
        Assert.Equal(50u, track.StartLba);
        Assert.Equal(10u, track.FrameCount);
        Assert.Equal(10L * ChdSectorSize, track.ByteLength);
        Assert.Equal(ChdSectorSize, track.SectorSize);
        Assert.Equal(expectedHeaderSize, track.SectorHeaderSize);
        Assert.Equal(expectedUserDataSize, track.UserDataSize);
    }

    [Theory]
    [InlineData("TRACK:1 TYPE:MODE1_RAW SUBTYPE:NONE FRAMES:1200")]
    [InlineData("TRACK:2 TYPE:MODE2_RAW SUBTYPE:NONE FRAMES:2400 PREGAP:150 PGTYPE:MODE1 PGSUB:NONE POSTGAP:0")]
    [InlineData("FRAMES:3600 TRACK:3 SUBTYPE:RW_RAW TYPE:AUDIO PREGAP:0")]
    [InlineData("  TRACK:4\tTYPE:MODE2_FORM1  SUBTYPE:NONE  FRAMES:500  \0\0garbage")]
    public void ParseTrackMetadata_ValidChtrCht2ChgdFormats_ToleratesExtraTokensWhitespaceAndNul(string metadata)
    {
        var track = ChdMetadataParser.ParseTrackMetadata(metadata, startLba: 100);

        Assert.Equal(100u, track.StartLba);
        Assert.Equal(ChdSectorSize, track.SectorSize);
        Assert.True(track.TrackNumber >= 1 && track.TrackNumber <= 4);
        Assert.True(track.FrameCount >= 500u);
    }

    [Theory]
    [InlineData("UNKNOWN_MODE")]
    [InlineData("MODE1/2048")]
    [InlineData("mode1_raw")]
    public void ParseTrackMode_UnknownType_ThrowsUnsupportedFormatException(string typeToken)
    {
        Assert.Throws<UnsupportedFormatException>(() => ChdMetadataParser.ParseTrackMode(typeToken));
    }

    [Fact]
    public void ParseTrackMetadata_UnknownTrackType_ThrowsUnsupportedFormatException()
    {
        Assert.Throws<UnsupportedFormatException>(() =>
            ChdMetadataParser.ParseTrackMetadata("TRACK:1 TYPE:BOGUS SUBTYPE:NONE FRAMES:10"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \t\r\n  ")]
    [InlineData("\0\0\0")]
    [InlineData("TYPE:MODE1_RAW SUBTYPE:NONE FRAMES:10")]
    [InlineData("TRACK:1 SUBTYPE:NONE FRAMES:10")]
    [InlineData("TRACK:1 TYPE:MODE1_RAW SUBTYPE:NONE")]
    [InlineData("TRACK:abc TYPE:MODE1_RAW SUBTYPE:NONE FRAMES:10")]
    [InlineData("TRACK:1 TYPE:MODE1_RAW SUBTYPE:NONE FRAMES:xyz")]
    [InlineData("TRACK:1 TYPE: SUBTYPE:NONE FRAMES:10")]
    public void ParseTrackMetadata_MalformedMetadata_ThrowsDiskReaderException(string? metadata)
    {
        Assert.Throws<DiskReaderException>(() => ChdMetadataParser.ParseTrackMetadata(metadata!));
    }

    [Theory]
    [InlineData(2048u, 1_572_864u, 3_221_225_472L)]
    [InlineData(2048u, 2_295_104u, 4_700_372_992L)]
    [InlineData(2048u, 4_173_824u, 8_547_991_552L)]
    public void CreateDvdTrack_LargeDvdSizes_Use64BitByteLength(uint hunkBytes, uint totalHunks, long expectedBytes)
    {
        var track = ChdMetadataParser.CreateDvdTrack(hunkBytes, totalHunks);

        Assert.Equal(0, track.TrackNumber);
        Assert.Equal(1u, track.SessionNumber);
        Assert.Equal(TrackMode.Mode1, track.Mode);
        Assert.Equal(0u, track.StartLba);
        Assert.Equal(totalHunks, track.FrameCount);
        Assert.Equal(expectedBytes, track.ByteLength);
        Assert.Equal((int)hunkBytes, track.SectorSize);
        Assert.Equal(0, track.SectorHeaderSize);
        Assert.Equal(2048, track.UserDataSize);
    }
}
