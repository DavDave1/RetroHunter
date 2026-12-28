using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using DiskReader;
using RetroHunter.Models;
using RetroHunter.Services;
using RetroHunter.Utils.Matchers;
using static RetroHunter.Models.GameSystemData;

namespace RetroHunter.Tests.MatchersTests;

public class MatcherUnitTests
{
    private static (GameSystem System, Dictionary<string, Rom> Dict, Rom Rom) CreateSystemWithRom(
        GameSystemType systemType, string hash)
    {
        var system = new GameSystem(systemType);
        var rom = new Rom { Hash = hash };
        var dict = new Dictionary<string, Rom> { [hash] = rom };
        return (system, dict, rom);
    }

    private static byte[] CreateBytes(int length, int seed = 1)
    {
        var data = new byte[length];
        new Random(seed).NextBytes(data);
        return data;
    }

    private static string Md5Hex(params byte[][] chunks)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        foreach (var chunk in chunks)
            hasher.AppendData(chunk);
        return Convert.ToHexStringLower(hasher.GetHashAndReset());
    }

    private static byte[] SwapPairs(byte[] data)
    {
        var result = (byte[])data.Clone();
        for (var i = 0; i + 1 < result.Length; i += 2)
            (result[i], result[i + 1]) = (result[i + 1], result[i]);
        return result;
    }

    private static byte[] SwapQuads(byte[] data)
    {
        var result = (byte[])data.Clone();
        for (var i = 0; i + 3 < result.Length; i += 4)
        {
            (result[i], result[i + 3]) = (result[i + 3], result[i]);
            (result[i + 1], result[i + 2]) = (result[i + 2], result[i + 1]);
        }

        return result;
    }

    #region Stream / Cartridge / FileName / Null Matchers

    [Fact]
    public void Md5Matcher_StreamSeam_MatchesAndCachesAcrossInstancesSharingCache()
    {
        var initial = Encoding.ASCII.GetBytes("UNMATCHED_ROM");
        var updated = Encoding.ASCII.GetBytes("MATCHED_ROM");
        var expectedHash = Md5Hex(updated);

        var (systemA, dictA, _) = CreateSystemWithRom(GameSystemType.Arcadia2001, expectedHash);
        var (systemB, dictB, expectedRom) = CreateSystemWithRom(GameSystemType.FairchildChannelF, expectedHash);

        var cache = new MatcherCache();
        var matcherA = new Md5Matcher(systemA, dictA, cache);
        var (miss, missFiles) = matcherA.FindRom(new MemoryStream(initial), "shared.bin");
        Assert.Null(miss);
        Assert.Equal(["shared.bin"], missFiles);
        Assert.True(cache.Md5Hashes.ContainsKey("shared.bin"));

        var matcherBShared = new Md5Matcher(systemB, dictB, cache);
        var (cachedMiss, _) = matcherBShared.FindRom(new MemoryStream(updated), "shared.bin");
        Assert.Null(cachedMiss);

        var matcherBFresh = new Md5Matcher(systemB, dictB, new MatcherCache());
        var (hit, hitFiles) = matcherBFresh.FindRom(new MemoryStream(updated), "shared.bin");
        Assert.Same(expectedRom, hit);
        Assert.Equal(["shared.bin"], hitFiles);
    }

    [Fact]
    public void Md5Matcher_StreamSeam_RejectsUnsupportedExtension()
    {
        var data = Encoding.ASCII.GetBytes("ATARI");
        var (system, dict, _) = CreateSystemWithRom(GameSystemType.Atari2600, Md5Hex(data));
        var matcher = new Md5Matcher(system, dict);

        var (found, files) = matcher.FindRom(new MemoryStream(data), "game.txt");

        Assert.Null(found);
        Assert.Equal(["game.txt"], files);
    }

    [Fact]
    public void ArduboyMatcher_StreamSeam_NormalizesLineEndingsAcrossBufferBoundary()
    {
        var prefix = new byte[64 * 1024 - 1];
        Array.Fill(prefix, (byte)'X');

        byte[] raw = [.. prefix, (byte)'\r', (byte)'\n', .. Encoding.ASCII.GetBytes("a\r\nb\rc\nd\r")];
        byte[] normalized = [.. prefix, (byte)'\n', .. Encoding.ASCII.GetBytes("a\nb\nc\nd\n")];
        var expectedHash = Md5Hex(normalized);

        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.Arduboy, expectedHash);
        var cache = new MatcherCache();
        var matcher = new ArduboyMatcher(system, dict, cache);

        var (found, files) = matcher.FindRom(new MemoryStream(raw), "game.hex");

        Assert.Same(expectedRom, found);
        Assert.Equal(["game.hex"], files);
        Assert.Empty(cache.Md5Hashes);
    }

    [Theory]
    [InlineData(".z64")]
    [InlineData(".v64")]
    [InlineData(".n64")]
    [InlineData(".N64")]
    public void N64Matcher_StreamSeam_HandlesAllByteOrders(string extension)
    {
        var z64 = CreateBytes(64 * 1024 + 512, seed: 11);
        var expectedHash = Md5Hex(z64);
        var input = extension.ToLowerInvariant() switch
        {
            ".z64" => z64,
            ".v64" => SwapPairs(z64),
            ".n64" => SwapQuads(z64),
            _ => throw new ArgumentOutOfRangeException(nameof(extension))
        };

        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.Nintendo64, expectedHash);
        var matcher = new N64Matcher(system, dict);

        var (found, files) = matcher.FindRom(new MemoryStream(input), $"rom{extension}");

        Assert.Same(expectedRom, found);
        Assert.Equal([$"rom{extension}"], files);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0x22)]
    public void NdsMatcher_StreamSeam_HashesHeaderArm9Arm7AndIcon(int headerStart)
    {
        const int headerSize = 0x160;
        const int iconSize = 0xA00;
        var arm9 = CreateBytes(0x40, seed: 21);
        var arm7 = CreateBytes(0x30, seed: 22);
        var icon = CreateBytes(iconSize, seed: 23);

        var arm9Offset = headerStart + headerSize + 0x20;
        var arm7Offset = arm9Offset + arm9.Length + 0x10;
        var iconOffset = arm7Offset + arm7.Length + 0x10;

        var rom = new byte[iconOffset + iconSize];
        if (headerStart == 0x22)
        {
            rom[0] = 0x2E;
            rom[1] = 0x00;
            rom[2] = 0x00;
            rom[3] = 0xEA;
            rom[0xB0] = 0x44;
            rom[0xB1] = 0x46;
            rom[0xB2] = 0x96;
            rom[0xB3] = 0x00;
        }

        BinaryPrimitives.WriteInt32LittleEndian(rom.AsSpan(headerStart + 0x20, 4), arm9Offset);
        BinaryPrimitives.WriteInt32LittleEndian(rom.AsSpan(headerStart + 0x2C, 4), arm9.Length);
        BinaryPrimitives.WriteInt32LittleEndian(rom.AsSpan(headerStart + 0x30, 4), arm7Offset);
        BinaryPrimitives.WriteInt32LittleEndian(rom.AsSpan(headerStart + 0x3C, 4), arm7.Length);
        BinaryPrimitives.WriteInt32LittleEndian(rom.AsSpan(headerStart + 0x68, 4), iconOffset);

        arm9.CopyTo(rom, arm9Offset);
        arm7.CopyTo(rom, arm7Offset);
        icon.CopyTo(rom, iconOffset);

        var header = rom.AsSpan(headerStart, headerSize).ToArray();
        var expectedHash = Md5Hex(header, arm9, arm7, icon);

        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.NintendoDS, expectedHash);
        var matcher = new NdsMatcher(system, dict);

        var (found, files) = matcher.FindRom(new MemoryStream(rom), "game.nds");

        Assert.Same(expectedRom, found);
        Assert.Equal(["game.nds"], files);
    }

    [Fact]
    public void NdsMatcher_StreamSeam_ReturnsNullForTooShortOrOversizedSections()
    {
        var (system, dict, _) = CreateSystemWithRom(GameSystemType.NintendoDS, "00000000000000000000000000000000");
        var matcher = new NdsMatcher(system, dict);

        Assert.Null(matcher.FindRom(new MemoryStream(new byte[0x100]), "short.nds").Item1);

        var oversized = new byte[0x200];
        BinaryPrimitives.WriteInt32LittleEndian(oversized.AsSpan(0x2C, 4), 10 * 1024 * 1024);
        BinaryPrimitives.WriteInt32LittleEndian(oversized.AsSpan(0x3C, 4), 10 * 1024 * 1024);
        Assert.Null(matcher.FindRom(new MemoryStream(oversized), "oversized.nds").Item1);
    }

    [Theory]
    [InlineData(new byte[] { 0x4E, 0x45, 0x53, 0x1A })]
    [InlineData(new byte[] { 0x46, 0x44, 0x53, 0x1A })]
    public void NesMatcher_StreamSeam_Skips16ByteHeaderAndMatchesUnheadered(byte[] tag)
    {
        var body = Encoding.ASCII.GetBytes("NES_SYNTHETIC_PAYLOAD");
        var header = new byte[16];
        tag.CopyTo(header, 0);
        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.Nes, Md5Hex(body));
        var matcher = new NesMatcher(system, dict);

        Assert.Same(expectedRom, matcher.FindRom(new MemoryStream([.. header, .. body]), "headered.nes").Item1);
        Assert.Same(expectedRom, matcher.FindRom(new MemoryStream(body), "raw.nes").Item1);
    }

    [Fact]
    public void HeaderSkipByTagMatcher_StreamSeam_ThrowsOnNonSeekableStreamWithoutHeader()
    {
        var body = Encoding.ASCII.GetBytes("NO_HEADER_NON_SEEKABLE");
        var (system, dict, _) = CreateSystemWithRom(GameSystemType.Nes, Md5Hex(body));
        var matcher = new NesMatcher(system, dict);

        Assert.Throws<NotSupportedException>(() =>
            matcher.FindRom(new NonSeekableReadStream(body), "game.nes"));
    }

    [Fact]
    public void Atari7800Matcher_StreamSeam_Skips128ByteHeaderAndMatchesUnheadered()
    {
        var body = CreateBytes(256, seed: 31);
        var header = new byte[128];
        byte[] tag = [0x01, 0x41, 0x54, 0x41, 0x52, 0x49, 0x37, 0x38, 0x30, 0x30];
        tag.CopyTo(header, 0);

        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.Atari7800, Md5Hex(body));
        var matcher = new Atari7800Matcher(system, dict);

        Assert.Same(expectedRom, matcher.FindRom(new MemoryStream([.. header, .. body]), "game.a78").Item1);
        Assert.Same(expectedRom, matcher.FindRom(new MemoryStream(body), "raw.a78").Item1);
    }

    [Fact]
    public void LynxMatcher_StreamSeam_Skips64ByteHeaderAndMatchesUnheadered()
    {
        var body = CreateBytes(256, seed: 32);
        var header = new byte[64];
        byte[] tag = [0x4C, 0x59, 0x4E, 0x58, 0x00];
        tag.CopyTo(header, 0);

        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.AtariLynx, Md5Hex(body));
        var matcher = new LynxMatcher(system, dict);

        Assert.Same(expectedRom, matcher.FindRom(new MemoryStream([.. header, .. body]), "game.lyx").Item1);
        Assert.Same(expectedRom, matcher.FindRom(new MemoryStream(body), "raw.lyx").Item1);
    }

    [Fact]
    public void SnesMatcher_StreamSeam_Skips512ByteCopierHeaderAndMatchesUnheadered()
    {
        var body = CreateBytes(8192, seed: 41);
        var header = new byte[512];

        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.SuperNintendo, Md5Hex(body));
        var matcher = new SnesMatcher(system, dict);

        Assert.Same(expectedRom, matcher.FindRom(new MemoryStream([.. header, .. body]), "game.smc").Item1);
        Assert.Same(expectedRom, matcher.FindRom(new MemoryStream(body), "game.sfc").Item1);
    }

    [Fact]
    public void PcEngineMatcher_StreamSeam_Skips512ByteHeaderAndMatchesUnheadered()
    {
        var body = CreateBytes(131072, seed: 42);
        var header = new byte[512];

        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.PcEngine, Md5Hex(body));
        var matcher = new PcEngineMatcher(system, dict);

        Assert.Same(expectedRom, matcher.FindRom(new MemoryStream([.. header, .. body]), "game.pce").Item1);
        Assert.Same(expectedRom, matcher.FindRom(new MemoryStream(body), "raw.pce").Item1);
    }

    [Fact]
    public void FileNameHashMatcher_StringSeam_HashesBaseNameWithoutExtension()
    {
        var expectedHash = Md5Hex(Encoding.UTF8.GetBytes("sf2ce"));
        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.Arcade, expectedHash);
        var matcher = new FileNameHashMatcher(system, dict);

        var (found, files) = matcher.FindRom("sf2ce.zip", "/roms/arcade/sf2ce.zip");

        Assert.Same(expectedRom, found);
        Assert.Equal(["/roms/arcade/sf2ce.zip"], files);

        var (foundDefaultPath, defaultFiles) = matcher.FindRom("sf2ce.zip");
        Assert.Same(expectedRom, foundDefaultPath);
        Assert.Equal(["sf2ce.zip"], defaultFiles);
    }

    [Fact]
    public void NullMatcher_AlwaysReturnsNullAndInputPath()
    {
        var (system, dict, _) = CreateSystemWithRom(GameSystemType.Atari2600, "abc");
        var matcher = new NullMatcher(system, dict);
        var file = new FileInfo(Path.Combine(Path.GetTempPath(), "never_opened.a26"));

        var (found, files) = matcher.FindRom(file);

        Assert.Null(found);
        Assert.Equal([file.FullName], files);
    }

    #endregion

    #region GameCubeMatcher

    [Fact]
    public void GameCubeMatcher_WithDolphinTool_UsesInjectedProcessRunnerAndFirstStdoutLine()
    {
        const string expectedHash = "0123456789abcdef0123456789abcdef";
        string? capturedExe = null;
        IReadOnlyList<string>? capturedArgs = null;

        var runner = new FakeProcessRunner((exe, args, onStdout, _) =>
        {
            capturedExe = exe;
            capturedArgs = args;
            onStdout?.Invoke(expectedHash);
            onStdout?.Invoke("ignored trailing line");
            return 0;
        });

        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.GameCube, expectedHash);
        var matcher = new GameCubeMatcher(
            system,
            dict,
            "/fake/DolphinTool",
            processRunner: runner,
            fileExists: p => p == "/fake/DolphinTool");

        var file = new FileInfo("/virtual/game.rvz");
        var (found, files) = matcher.FindRom(file);

        Assert.Same(expectedRom, found);
        Assert.Equal([file.FullName], files);
        Assert.Equal("/fake/DolphinTool", capturedExe);
        Assert.Equal(["verify", "-i", file.FullName, "-a", "rchash"], capturedArgs);
    }

    [Fact]
    public void GameCubeMatcher_WithDolphinTool_SkipsRunnerOnUnsupportedExtension()
    {
        var invoked = false;
        var runner = new FakeProcessRunner((_, _, _, _) =>
        {
            invoked = true;
            return 0;
        });

        var (system, dict, _) = CreateSystemWithRom(GameSystemType.GameCube, "abc");
        var matcher = new GameCubeMatcher(
            system,
            dict,
            "/fake/DolphinTool",
            processRunner: runner,
            fileExists: _ => true);

        var file = new FileInfo("/virtual/game.txt");
        var (found, files) = matcher.FindRom(file);

        Assert.Null(found);
        Assert.Equal([file.FullName], files);
        Assert.False(invoked);
    }

    [Fact]
    public void GameCubeMatcher_StreamSeam_HashesIsoHeaderApploaderAndDolSections()
    {
        const int baseHeaderSize = 0x2440;
        const int apploaderHeaderSize = 0x20;
        const uint apploaderBodySize = 0x40;
        const uint apploaderTrailerSize = 0x10;
        const uint dolInfoAddress = 0x2500;
        const int diskHeaderSize = baseHeaderSize + apploaderHeaderSize + (int)apploaderBodySize + (int)apploaderTrailerSize;

        var dolSection0 = CreateBytes(0x30, seed: 51);
        var dolSection1 = CreateBytes(0x20, seed: 52);
        const uint dolSection0Offset = 0x2600;
        const uint dolSection1Offset = 0x2650;

        var iso = new byte[0x2700];
        new Random(50).NextBytes(iso);

        // Disc magic at 0x1C
        byte[] magic = [0xC2, 0x33, 0x9F, 0x3D];
        magic.CopyTo(iso, 0x1C);

        // DOL info address at 0x420 (big-endian)
        BinaryPrimitives.WriteUInt32BigEndian(iso.AsSpan(0x420, 4), dolInfoAddress);

        // Apploader body and trailer sizes (big-endian)
        BinaryPrimitives.WriteUInt32BigEndian(iso.AsSpan(baseHeaderSize + 0x14, 4), apploaderBodySize);
        BinaryPrimitives.WriteUInt32BigEndian(iso.AsSpan(baseHeaderSize + 0x18, 4), apploaderTrailerSize);

        // DOL header at dolInfoAddress (18 offsets then 18 sizes, big-endian)
        Array.Clear(iso, (int)dolInfoAddress, 0xD8);
        BinaryPrimitives.WriteUInt32BigEndian(iso.AsSpan((int)dolInfoAddress, 4), dolSection0Offset);
        BinaryPrimitives.WriteUInt32BigEndian(iso.AsSpan((int)dolInfoAddress + 4, 4), dolSection1Offset);
        BinaryPrimitives.WriteUInt32BigEndian(iso.AsSpan((int)dolInfoAddress + 0x90, 4), (uint)dolSection0.Length);
        BinaryPrimitives.WriteUInt32BigEndian(iso.AsSpan((int)dolInfoAddress + 0x94, 4), (uint)dolSection1.Length);

        dolSection0.CopyTo(iso, (int)dolSection0Offset);
        dolSection1.CopyTo(iso, (int)dolSection1Offset);

        var expectedHash = Md5Hex(iso.AsSpan(0, diskHeaderSize).ToArray(), dolSection0, dolSection1);

        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.GameCube, expectedHash);
        var matcher = new GameCubeMatcher(system, dict, "", fileExists: _ => false);

        var (found, files) = matcher.FindRom(new MemoryStream(iso), "game.iso");

        Assert.Same(expectedRom, found);
        Assert.Equal(["game.iso"], files);
    }

    [Fact]
    public void GameCubeMatcher_StreamSeam_ReturnsNullOnInvalidMagicOrExtension()
    {
        var (system, dict, _) = CreateSystemWithRom(GameSystemType.GameCube, "abc");
        var matcher = new GameCubeMatcher(system, dict, "", fileExists: _ => false);

        var badIso = new byte[0x100];
        var (badMagicFound, badMagicFiles) = matcher.FindRom(new MemoryStream(badIso), "game.iso");
        Assert.Null(badMagicFound);
        Assert.Empty(badMagicFiles);

        var (badExtFound, badExtFiles) = matcher.FindRom(new MemoryStream(badIso), "game.txt");
        Assert.Null(badExtFound);
        Assert.Empty(badExtFiles);
    }

    #endregion

    #region Optical Disc Matchers

    [Fact]
    public void Ps1Matcher_HashesExeNameAndClampedExeData()
    {
        const string exeName = "SLUS_000.01";
        var systemCnf = Encoding.UTF8.GetBytes($"BOOT = cdrom:\\{exeName};1\nTCB = 4\n");

        var exeData = new byte[0x800 + 256];
        Encoding.ASCII.GetBytes("PS-X EXE").CopyTo(exeData, 0);
        // Header FileSize = 100 -> hash length = min(100 + 2048, exeData.Length) = 2148
        BinaryPrimitives.WriteInt32LittleEndian(exeData.AsSpan(28, 4), 100);
        new Random(61).NextBytes(exeData.AsSpan(32));

        var expectedHash = Md5Hex(Encoding.ASCII.GetBytes(exeName), exeData.AsSpan(0, 2148).ToArray());
        var tracks = new List<string> { "game.cue", "game.bin" };
        var fakeImage = new FakeDiskImage(
            files: new Dictionary<string, byte[]>
            {
                ["SYSTEM.CNF"] = systemCnf,
                [exeName] = exeData
            },
            trackFiles: tracks);
        var factory = new FakeDiskImageFactory(fakeImage);

        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.PlayStation, expectedHash);
        var matcher = new Ps1Matcher(system, dict, diskImageFactory: factory);

        var (found, files) = matcher.FindRom(new FileInfo("game.cue"));

        Assert.Same(expectedRom, found);
        Assert.Equal(tracks, files);
        Assert.True(fakeImage.Disposed);
        Assert.Equal(DiskImage.ReadMode.SkipAudioTracks, factory.LastReadMode);
    }

    [Fact]
    public void Ps1Matcher_ReturnsNullOnInvalidExeHeaderOrMissingSystemCnf()
    {
        var (system, dict, _) = CreateSystemWithRom(GameSystemType.PlayStation, "abc");

        var noCnf = new FakeDiskImage();
        var matcherNoCnf = new Ps1Matcher(system, dict, diskImageFactory: new FakeDiskImageFactory(noCnf));
        Assert.Null(matcherNoCnf.FindRom(new FileInfo("game.cue")).Item1);
        Assert.True(noCnf.Disposed);

        var badExe = new FakeDiskImage(files: new Dictionary<string, byte[]>
        {
            ["SYSTEM.CNF"] = Encoding.UTF8.GetBytes("BOOT = cdrom:\\BAD.EXE;1\n"),
            ["BAD.EXE"] = new byte[0x800]
        });
        var matcherBadExe = new Ps1Matcher(system, dict, diskImageFactory: new FakeDiskImageFactory(badExe));
        Assert.Null(matcherBadExe.FindRom(new FileInfo("game.cue")).Item1);
        Assert.True(badExe.Disposed);
    }

    [Fact]
    public void Ps2Matcher_HashesExeNameAndFullExeData()
    {
        const string exeName = "SLUS_200.01";
        var systemCnf = Encoding.UTF8.GetBytes($"BOOT2 = cdrom0:\\{exeName};1\nVER = 1.00\n");
        var exeData = CreateBytes(1024, seed: 62);
        var expectedHash = Md5Hex(Encoding.ASCII.GetBytes(exeName), exeData);
        var tracks = new List<string> { "game.iso" };

        var fakeImage = new FakeDiskImage(
            files: new Dictionary<string, byte[]>
            {
                ["SYSTEM.CNF"] = systemCnf,
                [exeName] = exeData
            },
            trackFiles: tracks);
        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.PlayStation2, expectedHash);
        var matcher = new Ps2Matcher(system, dict, diskImageFactory: new FakeDiskImageFactory(fakeImage));

        var (found, files) = matcher.FindRom(new FileInfo("game.iso"));

        Assert.Same(expectedRom, found);
        Assert.Equal(tracks, files);
        Assert.True(fakeImage.Disposed);
    }

    [Fact]
    public void PspMatcher_HashesParamSfoAndEbootBin()
    {
        var paramSfo = CreateBytes(128, seed: 63);
        var eboot = CreateBytes(256, seed: 64);
        var expectedHash = Md5Hex(paramSfo, eboot);

        var fakeImage = new FakeDiskImage(
            files: new Dictionary<string, byte[]>
            {
                [@"PSP_GAME\PARAM.SFO"] = paramSfo,
                [@"PSP_GAME\SYSDIR\EBOOT.BIN"] = eboot
            });
        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.Psp, expectedHash);
        var matcher = new PspMatcher(system, dict, diskImageFactory: new FakeDiskImageFactory(fakeImage));

        var file = new FileInfo("/virtual/psp.iso");
        var (found, files) = matcher.FindRom(file);

        Assert.Same(expectedRom, found);
        Assert.Equal([file.FullName], files);
        Assert.True(fakeImage.Disposed);
    }

    [Fact]
    public void DreamcastMatcher_HashesFirst256BytesOfVolumeHeaderAndBootFile()
    {
        const string bootName = "1ST_READ.BIN";
        var volumeHeader = CreateBytes(512, seed: 65);
        Encoding.ASCII.GetBytes("SEGA SEGAKATANA ").CopyTo(volumeHeader, 0);
        Array.Fill(volumeHeader, (byte)' ', 96, 16);
        Encoding.ASCII.GetBytes(bootName).CopyTo(volumeHeader, 96);

        var bootData = CreateBytes(320, seed: 66);
        var expectedHash = Md5Hex(volumeHeader.AsSpan(0, 256).ToArray(), bootData);
        var tracks = new List<string> { "dc.cue", "track03.bin" };

        var fakeImage = new FakeDiskImage(
            files: new Dictionary<string, byte[]> { [bootName] = bootData },
            volumeHeader: volumeHeader,
            trackFiles: tracks);
        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.Dreamcast, expectedHash);
        var matcher = new DreamcastMatcher(system, dict, diskImageFactory: new FakeDiskImageFactory(fakeImage));

        var (found, files) = matcher.FindRom(new FileInfo("dc.cue"));

        Assert.Same(expectedRom, found);
        Assert.Equal(tracks, files);
        Assert.True(fakeImage.Disposed);
    }

    [Fact]
    public void DreamcastMatcher_ReturnsNullOnNullOrInvalidVolumeHeader()
    {
        var (system, dict, _) = CreateSystemWithRom(GameSystemType.Dreamcast, "abc");

        var nullHeader = new FakeDiskImage(volumeHeader: null);
        Assert.Null(new DreamcastMatcher(system, dict, diskImageFactory: new FakeDiskImageFactory(nullHeader))
            .FindRom(new FileInfo("dc.cue")).Item1);

        var badHeader = new FakeDiskImage(volumeHeader: new byte[256]);
        Assert.Null(new DreamcastMatcher(system, dict, diskImageFactory: new FakeDiskImageFactory(badHeader))
            .FindRom(new FileInfo("dc.cue")).Item1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void JaguarCDMatcher_HashesMultiSectorBootCodeWithOptionalByteSwap(bool byteSwapped)
    {
        const int sectorSize = 2352;
        const int headerIdOffset = 64;
        const string headerId = "ATARI APPROVED DATA HEADER ATRI ";
        var bootCodeSizeStart = headerIdOffset + headerId.Length + 4;
        var bootCodeStart = bootCodeSizeStart + 4;
        var firstSectorBootBytes = sectorSize - bootCodeStart;
        var bootCode = CreateBytes(firstSectorBootBytes + 500, seed: 67);

        var sector0 = new byte[sectorSize];
        Encoding.ASCII.GetBytes(headerId).CopyTo(sector0, headerIdOffset);
        BinaryPrimitives.WriteUInt32BigEndian(sector0.AsSpan(bootCodeSizeStart, 4), (uint)bootCode.Length);
        bootCode.AsSpan(0, firstSectorBootBytes).CopyTo(sector0.AsSpan(bootCodeStart));

        var sector1 = new byte[sectorSize];
        bootCode.AsSpan(firstSectorBootBytes).CopyTo(sector1);

        if (byteSwapped)
        {
            sector0 = SwapPairs(sector0);
            sector1 = SwapPairs(sector1);
        }

        var expectedHash = Md5Hex(bootCode);
        var tracks = new List<string> { "jag.cue", "jag.bin" };
        var fakeImage = new FakeDiskImage(
            rawSectors: new Dictionary<(uint Sector, uint Track, uint Session), byte[]>
            {
                [(0, 0, 2)] = sector0,
                [(1, 0, 2)] = sector1
            },
            trackFiles: tracks);
        var factory = new FakeDiskImageFactory(fakeImage);

        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.AtariJaguarCD, expectedHash);
        var matcher = new JaguarCDMatcher(system, dict, diskImageFactory: factory);

        var (found, files) = matcher.FindRom(new FileInfo("jag.cue"));

        Assert.Same(expectedRom, found);
        Assert.Equal(tracks, files);
        Assert.True(fakeImage.Disposed);
        Assert.Equal(DiskImage.ReadMode.TreatAudioTracksAsData, factory.LastReadMode);
    }

    [Fact]
    public void NeoGeoCDMatcher_ConcatenatesPrgFilesFromIplTxt()
    {
        var prg1 = CreateBytes(100, seed: 68);
        var prg2 = CreateBytes(150, seed: 69);
        var ipl = Encoding.UTF8.GetBytes("MAIN.PRG,0,0\nMUSIC.PCM,0,0\nSUB.PRG,0,0\n");
        var expectedHash = Md5Hex(prg1, prg2);
        var tracks = new List<string> { "neogeo.cue", "neogeo.bin" };

        var fakeImage = new FakeDiskImage(
            files: new Dictionary<string, byte[]>
            {
                ["IPL.TXT"] = ipl,
                ["MAIN.PRG"] = prg1,
                ["SUB.PRG"] = prg2
            },
            trackFiles: tracks);
        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.NeoGeoCD, expectedHash);
        var matcher = new NeoGeoCDMatcher(system, dict, diskImageFactory: new FakeDiskImageFactory(fakeImage));

        var (found, files) = matcher.FindRom(new FileInfo("neogeo.cue"));

        Assert.Same(expectedRom, found);
        Assert.Equal(tracks, files);
        Assert.True(fakeImage.Disposed);
    }

    [Fact]
    public void PcEngineCDMatcher_HashesDiscTitleAndBootCode()
    {
        var header = new byte[128];
        header[0] = 0x00;
        header[1] = 0x00;
        header[2] = 0x02; // boot sector = 2
        header[3] = 0x01; // boot length = 1 sector (2048 bytes)
        Encoding.ASCII.GetBytes("PC Engine CD-ROM SYSTEM").CopyTo(header, 32);
        var discTitle = Encoding.ASCII.GetBytes("SYNTHETIC_PCECD_TITLE!"); // 22 bytes
        discTitle.CopyTo(header, 106);

        var bootCode = CreateBytes(2048, seed: 70);
        var expectedHash = Md5Hex(discTitle, bootCode);
        var tracks = new List<string> { "pcecd.cue", "track02.bin" };

        var fakeImage = new FakeDiskImage(
            rawSectors: new Dictionary<(uint Sector, uint Track, uint Session), byte[]>
            {
                [(1, 0, 1)] = header,
                [(2, 0, 1)] = bootCode
            },
            trackFiles: tracks);
        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.PcEngineCD, expectedHash);
        var matcher = new PcEngineCDMatcher(system, dict, diskImageFactory: new FakeDiskImageFactory(fakeImage));

        var (found, files) = matcher.FindRom(new FileInfo("pcecd.cue"));

        Assert.Same(expectedRom, found);
        Assert.Equal(tracks, files);
        Assert.True(fakeImage.Disposed);
    }

    [Fact]
    public void PcFxMatcher_FindsHeaderOnLaterTrackAndHashesBootCode()
    {
        var nonPcFxHeader = new byte[32];
        var pcFxHeader = new byte[32];
        Encoding.ASCII.GetBytes("PC-FX:Hu_CD-ROM").CopyTo(pcFxHeader, 0);

        var volumeHeader = new byte[128];
        BinaryPrimitives.WriteUInt32LittleEndian(volumeHeader.AsSpan(32, 4), 5); // boot sector
        BinaryPrimitives.WriteUInt32LittleEndian(volumeHeader.AsSpan(36, 4), 1); // boot length in sectors

        var bootCode = CreateBytes(2048, seed: 71);
        var expectedHash = Md5Hex(bootCode);
        var tracks = new List<string> { "pcfx.cue", "track02.bin" };

        var fakeImage = new FakeDiskImage(
            rawSectors: new Dictionary<(uint Sector, uint Track, uint Session), byte[]>
            {
                [(0, 0, 1)] = nonPcFxHeader,
                [(0, 1, 1)] = pcFxHeader,
                [(1, 1, 1)] = volumeHeader,
                [(5, 1, 1)] = bootCode
            },
            trackFiles: tracks);
        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.PcFx, expectedHash);
        var matcher = new PcFxMatcher(system, dict, diskImageFactory: new FakeDiskImageFactory(fakeImage));

        var (found, files) = matcher.FindRom(new FileInfo("pcfx.cue"));

        Assert.Same(expectedRom, found);
        Assert.Equal(tracks, files);
        Assert.True(fakeImage.Disposed);
    }

    [Fact]
    public void PcFxMatcher_FallsBackToPcEngineCDUsingInjectedDiskImageFactory()
    {
        var pceHeader = new byte[128];
        pceHeader[2] = 0x03;
        pceHeader[3] = 0x01;
        Encoding.ASCII.GetBytes("PC Engine CD-ROM SYSTEM").CopyTo(pceHeader, 32);
        var discTitle = Encoding.ASCII.GetBytes("FALLBACK_PCECD_TITLE!!");
        discTitle.CopyTo(pceHeader, 106);

        var bootCode = CreateBytes(2048, seed: 72);
        var expectedHash = Md5Hex(discTitle, bootCode);
        var tracks = new List<string> { "hybrid.cue" };

        var fakeImage = new FakeDiskImage(
            rawSectors: new Dictionary<(uint Sector, uint Track, uint Session), byte[]>
            {
                // Sector 0 missing PC-FX header so PcFxMatcher falls back to PcEngineCDMatcher
                [(1, 0, 1)] = pceHeader,
                [(3, 0, 1)] = bootCode
            },
            trackFiles: tracks);
        var factory = new FakeDiskImageFactory(fakeImage);

        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.PcFx, expectedHash);
        var matcher = new PcFxMatcher(system, dict, diskImageFactory: factory);

        var (found, files) = matcher.FindRom(new FileInfo("hybrid.cue"));

        Assert.Same(expectedRom, found);
        Assert.Equal(tracks, files);
        Assert.Equal(2, factory.OpenCount);
        Assert.True(fakeImage.Disposed);
    }

    [Theory]
    [InlineData(GameSystemType.Saturn, "SEGA SEGASATURN")]
    [InlineData(GameSystemType.SegaCD, "SEGADISCSYSTEM")]
    public void SegaSaturnAndCDMatcher_HashesFirst512BytesOfVolumeHeader(GameSystemType systemType, string identifier)
    {
        var volumeHeader = CreateBytes(1024, seed: 73);
        Encoding.ASCII.GetBytes(identifier).CopyTo(volumeHeader, 0);
        var expectedHash = Md5Hex(volumeHeader.AsSpan(0, 512).ToArray());
        var tracks = new List<string> { "sega.cue", "sega.bin" };

        var fakeImage = new FakeDiskImage(volumeHeader: volumeHeader, trackFiles: tracks);
        var (system, dict, expectedRom) = CreateSystemWithRom(systemType, expectedHash);
        var matcher = new SegaSaturnAndCDMatcher(system, dict, diskImageFactory: new FakeDiskImageFactory(fakeImage));

        var (found, files) = matcher.FindRom(new FileInfo("sega.cue"));

        Assert.Same(expectedRom, found);
        Assert.Equal(tracks, files);
        Assert.True(fakeImage.Disposed);
    }

    [Fact]
    public void SegaSaturnAndCDMatcher_ThrowsOnInvalidSystemType()
    {
        var fakeImage = new FakeDiskImage(volumeHeader: new byte[512]);
        var (system, dict, _) = CreateSystemWithRom(GameSystemType.Dreamcast, "abc");
        var matcher = new SegaSaturnAndCDMatcher(system, dict, diskImageFactory: new FakeDiskImageFactory(fakeImage));

        Assert.Throws<ArgumentException>(() => matcher.FindRom(new FileInfo("sega.cue")));
    }

    [Fact]
    public void ThreeDOMatcher_HashesVolumeHeaderAndLaunchMe()
    {
        var volumeHeader = CreateBytes(132, seed: 74);
        var launchMe = CreateBytes(512, seed: 75);
        var expectedHash = Md5Hex(volumeHeader, launchMe);
        var tracks = new List<string> { "3do.cue", "3do.bin" };

        var fakeImage = new FakeDiskImage(
            files: new Dictionary<string, byte[]> { ["LaunchMe"] = launchMe },
            volumeHeader: volumeHeader,
            trackFiles: tracks);
        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.ThreeDo, expectedHash);
        var matcher = new ThreeDOMatcher(system, dict, diskImageFactory: new FakeDiskImageFactory(fakeImage));

        var (found, files) = matcher.FindRom(new FileInfo("3do.cue"));

        Assert.Same(expectedRom, found);
        Assert.Equal(tracks, files);
        Assert.True(fakeImage.Disposed);
    }

    #endregion

    #region MatcherFactory

    [Fact]
    public void MatcherFactory_ParameterlessConstructor_CreatesMatchers()
    {
        var factory = new MatcherFactory();
        var settings = new RetroHunterSettings();
        var ps1 = new GameSystem(GameSystemType.PlayStation);

        var matcher = factory.CreateMatcher([], ps1, settings);

        Assert.IsType<Ps1Matcher>(matcher);
    }

    [Fact]
    public void MatcherFactory_ForwardsInjectedDiskImageFactoryAndProcessRunner()
    {
        var diskImage = new FakeDiskImage();
        var diskFactory = new FakeDiskImageFactory(diskImage);
        var runnerCalled = false;
        var processRunner = new FakeProcessRunner((_, _, onStdout, _) =>
        {
            runnerCalled = true;
            onStdout?.Invoke("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa");
            return 0;
        });

        var factory = new MatcherFactory(diskFactory, processRunner);
        var settings = new RetroHunterSettings { DolphinToolExePath = Path.GetFileName(Environment.ProcessPath!) };

        // Forwarded to optical disc matchers
        var ps1Matcher = factory.CreateMatcher([], new GameSystem(GameSystemType.PlayStation), settings);
        ps1Matcher.FindRom(new FileInfo("fake.cue"));
        Assert.Equal(1, diskFactory.OpenCount);

        var pcfxMatcher = factory.CreateMatcher([], new GameSystem(GameSystemType.PcFx), settings);
        pcfxMatcher.FindRom(new FileInfo("fake.cue"));
        Assert.Equal(3, diskFactory.OpenCount);

        // Forwarded to GameCube/Wii matcher
        var gcSettings = new RetroHunterSettings { DolphinToolExePath = Environment.ProcessPath! };
        var gcMatcher = factory.CreateMatcher([], new GameSystem(GameSystemType.GameCube), gcSettings);
        gcMatcher.FindRom(new FileInfo("fake.rvz"));
        Assert.True(runnerCalled);
    }

    #endregion

    #region Test Fakes

    private sealed class FakeDiskImageFactory(IDiskImage diskImage) : IDiskImageFactory
    {
        public int OpenCount { get; private set; }
        public DiskImage.ReadMode? LastReadMode { get; private set; }

        public IDiskImage Open(string filePath, DiskImage.ReadMode readMode = DiskImage.ReadMode.SkipAudioTracks)
        {
            OpenCount++;
            LastReadMode = readMode;
            return diskImage;
        }
    }

    private sealed class FakeDiskImage(
        Dictionary<string, byte[]>? files = null,
        byte[]? volumeHeader = null,
        Dictionary<(uint Sector, uint Track, uint Session), byte[]>? rawSectors = null,
        List<string>? trackFiles = null) : IDiskImage
    {
        public bool Disposed { get; private set; }

        public void Dispose()
        {
            Disposed = true;
        }

        public List<string> GetAllTrackFiles() => trackFiles ?? [];

        public byte[]? ReadFile(string filename) =>
            files != null && files.TryGetValue(filename, out var data) ? data : null;

        public byte[]? GetVolumeHeader() => volumeHeader;

        public bool ReadDataRaw(byte[] buffer, uint sector, uint track, uint session = 1)
        {
            if (rawSectors == null || !rawSectors.TryGetValue((sector, track, session), out var data))
                return false;

            var count = Math.Min(buffer.Length, data.Length);
            Array.Copy(data, 0, buffer, 0, count);
            return true;
        }
    }

    private sealed class FakeProcessRunner(
        Func<string, IReadOnlyList<string>, Action<string>?, Action<string>?, int> handler) : IProcessRunner
    {
        public Task<int> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            Action<string>? onStandardOutput = null,
            Action<string>? onStandardError = null)
        {
            return Task.FromResult(handler(fileName, arguments, onStandardOutput, onStandardError));
        }
    }

    private sealed class NonSeekableReadStream(byte[] data) : Stream
    {
        private int _position;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var available = Math.Min(count, data.Length - _position);
            if (available <= 0) return 0;
            Array.Copy(data, _position, buffer, offset, available);
            _position += available;
            return available;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    #endregion
}