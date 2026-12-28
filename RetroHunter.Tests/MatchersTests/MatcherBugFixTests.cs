using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using RetroHunter.Models;
using RetroHunter.Services;
using RetroHunter.Utils.Matchers;
using static RetroHunter.Models.GameSystemData;

namespace RetroHunter.Tests.MatchersTests;

public class MatcherBugFixTests : IDisposable
{
    private readonly string _tempDir;

    public MatcherBugFixTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"RetroHunter_MatcherBugFixTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    private string WriteTempFile(string fileName, byte[] content)
    {
        var path = Path.Combine(_tempDir, fileName);
        File.WriteAllBytes(path, content);
        return path;
    }

    private string WriteTempZip(string zipFileName, string entryName, byte[] content)
    {
        var path = Path.Combine(_tempDir, zipFileName);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        var entry = zip.CreateEntry(entryName);
        using var stream = entry.Open();
        stream.Write(content);
        return path;
    }

    private static (GameSystem System, Dictionary<string, Rom> Dict, Rom Rom) CreateSystemWithRom(
        GameSystemType systemType, string hash)
    {
        var system = new GameSystem(systemType);
        var rom = new Rom { Hash = hash };
        var dict = new Dictionary<string, Rom> { [hash] = rom };
        return (system, dict, rom);
    }

    private static byte[] SwapPairs(byte[] bigEndian)
    {
        var result = (byte[])bigEndian.Clone();
        for (var i = 0; i + 1 < result.Length; i += 2)
            (result[i], result[i + 1]) = (result[i + 1], result[i]);
        return result;
    }

    private static byte[] SwapQuads(byte[] bigEndian)
    {
        var result = (byte[])bigEndian.Clone();
        for (var i = 0; i + 3 < result.Length; i += 4)
        {
            (result[i], result[i + 3]) = (result[i + 3], result[i]);
            (result[i + 1], result[i + 2]) = (result[i + 2], result[i + 1]);
        }

        return result;
    }

    private static byte[] CreateDeterministicBytes(int length, int seed = 42)
    {
        var data = new byte[length];
        new Random(seed).NextBytes(data);
        return data;
    }

    [Theory]
    [InlineData("game.NES", false)]
    [InlineData("game.ZIP", true)]
    [InlineData("game.Zip", true)]
    public void NesMatcher_SupportsCaseInsensitiveExtensions(string fileName, bool zipped)
    {
        byte[] header = [0x4E, 0x45, 0x53, 0x1A, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        var body = Encoding.ASCII.GetBytes("NES_TEST_ROM_BODY");
        byte[] romBytes = [.. header, .. body];
        var expectedHash = Convert.ToHexStringLower(MD5.HashData(body));

        var path = zipped
            ? WriteTempZip(fileName, "inner.NES", romBytes)
            : WriteTempFile(fileName, romBytes);

        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.Nes, expectedHash);
        var matcher = new NesMatcher(system, dict);

        var (found, _) = matcher.FindRom(new FileInfo(path));

        Assert.Same(expectedRom, found);
    }

    [Theory]
    [InlineData(".z64")]
    [InlineData(".Z64")]
    [InlineData(".v64")]
    [InlineData(".V64")]
    [InlineData(".n64")]
    [InlineData(".N64")]
    public void N64Matcher_EquivalentFormatsAndCaseInsensitiveExtensions(string extension)
    {
        // Exceed 64 KB buffer to exercise chunked streaming across buffer boundaries
        var z64Bytes = CreateDeterministicBytes(64 * 1024 + 1024, seed: 123);
        var expectedHash = Convert.ToHexStringLower(MD5.HashData(z64Bytes));

        var fileBytes = extension.ToLowerInvariant() switch
        {
            ".z64" => z64Bytes,
            ".v64" => SwapPairs(z64Bytes),
            ".n64" => SwapQuads(z64Bytes),
            _ => throw new ArgumentOutOfRangeException(nameof(extension))
        };

        var path = WriteTempFile($"test{extension}", fileBytes);
        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.Nintendo64, expectedHash);
        var matcher = new N64Matcher(system, dict);

        var (found, _) = matcher.FindRom(new FileInfo(path));

        Assert.Same(expectedRom, found);
    }

    [Theory]
    [InlineData(".v64", 1)]
    [InlineData(".n64", 3)]
    public void N64Matcher_ZippedSwappedFormats_IgnoreTrailingIncompleteBytes(string extension, int trailingBytes)
    {
        var aligned = CreateDeterministicBytes(4096, seed: 7);
        var expectedHash = Convert.ToHexStringLower(MD5.HashData(aligned));

        var swapped = extension == ".v64" ? SwapPairs(aligned) : SwapQuads(aligned);
        byte[] withTrailing = [.. swapped, .. Enumerable.Repeat((byte)0xFF, trailingBytes)];

        var path = WriteTempZip($"rom_{trailingBytes}.ZIP", $"game{extension.ToUpperInvariant()}", withTrailing);
        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.Nintendo64, expectedHash);
        var matcher = new N64Matcher(system, dict);

        var (found, _) = matcher.FindRom(new FileInfo(path));

        Assert.Same(expectedRom, found);
    }

    [Fact]
    public void Md5Matcher_CacheIsInstanceScoped_AndDoesNotStayStaleAcrossInstances()
    {
        var path = WriteTempFile("mutable.a26", [1, 2, 3, 4]);
        var updatedContent = new byte[] { 5, 6, 7, 8 };
        var updatedHash = Convert.ToHexStringLower(MD5.HashData(updatedContent));

        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.Atari2600, updatedHash);

        // First matcher caches the initial unmatched hash
        var firstMatcher = new Md5Matcher(system, dict);
        var (firstResult, _) = firstMatcher.FindRom(new FileInfo(path));
        Assert.Null(firstResult);

        // Overwrite the file with matching content
        File.WriteAllBytes(path, updatedContent);

        // A new matcher instance must not reuse a static cache entry from firstMatcher
        var secondMatcher = new Md5Matcher(system, dict);
        var (secondResult, _) = secondMatcher.FindRom(new FileInfo(path));
        Assert.Same(expectedRom, secondResult);
    }

    [Fact]
    public void ArchiveInnerExtensionCache_IsInstanceScoped_AndDoesNotStayStaleAcrossInstances()
    {
        var romBytes = Encoding.ASCII.GetBytes("ATARI_ROM");
        var expectedHash = Convert.ToHexStringLower(MD5.HashData(romBytes));
        var path = WriteTempZip("archive.zip", "wrong.txt", romBytes);

        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.Atari2600, expectedHash);

        var firstMatcher = new Md5Matcher(system, dict);
        var (firstResult, _) = firstMatcher.FindRom(new FileInfo(path));
        Assert.Null(firstResult);

        // Replace zip contents with a supported extension
        File.Delete(path);
        WriteTempZip("archive.zip", "game.A26", romBytes);

        var secondMatcher = new Md5Matcher(system, dict);
        var (secondResult, _) = secondMatcher.FindRom(new FileInfo(path));
        Assert.Same(expectedRom, secondResult);
    }

    [Fact]
    public void Matchers_ConcurrentCalls_AreThreadSafe()
    {
        const int fileCount = 16;

        // Prepare Atari2600 files for Md5Matcher
        var md5Dict = new Dictionary<string, Rom>();
        var md5Files = new List<(FileInfo File, Rom Expected)>();
        var md5System = new GameSystem(GameSystemType.Atari2600);

        // Prepare N64 files (.z64/.v64/.n64) for N64Matcher
        var n64Dict = new Dictionary<string, Rom>();
        var n64Files = new List<(FileInfo File, Rom Expected)>();
        var n64System = new GameSystem(GameSystemType.Nintendo64);

        // Prepare Arcade files for FileNameHashMatcher
        var fnDict = new Dictionary<string, Rom>();
        var fnFiles = new List<(FileInfo File, Rom Expected)>();
        var fnSystem = new GameSystem(GameSystemType.Arcade);

        for (var i = 0; i < fileCount; i++)
        {
            var data = CreateDeterministicBytes(1024 + i * 32, seed: 1000 + i);
            var md5Hash = Convert.ToHexStringLower(MD5.HashData(data));
            var md5Rom = new Rom { Hash = md5Hash };
            md5Dict[md5Hash] = md5Rom;
            var md5Path = WriteTempFile($"md5_{i}.a26", data);
            md5Files.Add((new FileInfo(md5Path), md5Rom));

            var n64Data = CreateDeterministicBytes(2048 + i * 16, seed: 2000 + i);
            var n64Hash = Convert.ToHexStringLower(MD5.HashData(n64Data));
            var n64Rom = new Rom { Hash = n64Hash };
            n64Dict[n64Hash] = n64Rom;
            var (ext, swapped) = (i % 3) switch
            {
                0 => (".z64", n64Data),
                1 => (".v64", SwapPairs(n64Data)),
                _ => (".n64", SwapQuads(n64Data))
            };
            var n64Path = WriteTempFile($"n64_{i}{ext}", swapped);
            n64Files.Add((new FileInfo(n64Path), n64Rom));

            var baseName = $"arcade_rom_{i}";
            var fnHash = Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(baseName)));
            var fnRom = new Rom { Hash = fnHash };
            fnDict[fnHash] = fnRom;
            var fnPath = WriteTempFile($"{baseName}.zip", [0x50, 0x4B]);
            fnFiles.Add((new FileInfo(fnPath), fnRom));
        }

        var sharedMd5Matcher = new Md5Matcher(md5System, md5Dict);
        var sharedN64Matcher = new N64Matcher(n64System, n64Dict);
        var sharedFnMatcher = new FileNameHashMatcher(fnSystem, fnDict);

        Parallel.For(0, 200, i =>
        {
            var idx = i % fileCount;

            var (md5Found, _) = sharedMd5Matcher.FindRom(md5Files[idx].File);
            Assert.Same(md5Files[idx].Expected, md5Found);

            var (n64Found, _) = sharedN64Matcher.FindRom(n64Files[idx].File);
            Assert.Same(n64Files[idx].Expected, n64Found);

            var (fnFound, _) = sharedFnMatcher.FindRom(fnFiles[idx].File);
            Assert.Same(fnFiles[idx].Expected, fnFound);
        });
    }

    [Fact]
    public void HeaderSkipByTagMatcher_MatchesWithAndWithoutHeader()
    {
        var body = Encoding.ASCII.GetBytes("HEADER_TAG_BODY_DATA");
        var expectedHash = Convert.ToHexStringLower(MD5.HashData(body));
        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.Nes, expectedHash);
        var matcher = new NesMatcher(system, dict);

        byte[] header = [0x4E, 0x45, 0x53, 0x1A, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        var withHeaderPath = WriteTempFile("with_header.nes", [.. header, .. body]);
        var withoutHeaderPath = WriteTempFile("no_header.nes", body);

        var (withHeaderFound, _) = matcher.FindRom(new FileInfo(withHeaderPath));
        var (withoutHeaderFound, _) = matcher.FindRom(new FileInfo(withoutHeaderPath));

        Assert.Same(expectedRom, withHeaderFound);
        Assert.Same(expectedRom, withoutHeaderFound);
    }

    [Fact]
    public void HeaderSkipBySizeMatcher_MatchesWithAndWithoutCopierHeader()
    {
        var body = CreateDeterministicBytes(8192, seed: 55);
        var expectedHash = Convert.ToHexStringLower(MD5.HashData(body));
        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.SuperNintendo, expectedHash);
        var matcher = new SnesMatcher(system, dict);

        var copierHeader = new byte[512];
        var withHeaderPath = WriteTempFile("with_header.smc", [.. copierHeader, .. body]);
        var withoutHeaderPath = WriteTempFile("no_header.sfc", body);

        var (withHeaderFound, _) = matcher.FindRom(new FileInfo(withHeaderPath));
        var (withoutHeaderFound, _) = matcher.FindRom(new FileInfo(withoutHeaderPath));

        Assert.Same(expectedRom, withHeaderFound);
        Assert.Same(expectedRom, withoutHeaderFound);
    }

    [Fact]
    public void ArduboyMatcher_NormalizesCrLfAndCrIncludingAcrossChunkBoundary()
    {
        // Place '\r' at index 65535 and '\n' at index 65536 to span the 64 KB buffer boundary
        var prefix = new byte[64 * 1024 - 1];
        Array.Fill(prefix, (byte)'A');

        var raw = new MemoryStream();
        raw.Write(prefix);
        raw.Write([(byte)'\r', (byte)'\n']); // spans chunk boundary
        raw.Write(Encoding.ASCII.GetBytes("line1\r\nline2\rline3\nline4\r"));

        var expected = new MemoryStream();
        expected.Write(prefix);
        expected.Write([(byte)'\n']);
        expected.Write(Encoding.ASCII.GetBytes("line1\nline2\nline3\nline4\n"));

        var expectedHash = Convert.ToHexStringLower(MD5.HashData(expected.ToArray()));
        var path = WriteTempFile("sketch.HEX", raw.ToArray());

        var (system, dict, expectedRom) = CreateSystemWithRom(GameSystemType.Arduboy, expectedHash);
        var matcher = new ArduboyMatcher(system, dict);

        var (found, _) = matcher.FindRom(new FileInfo(path));

        Assert.Same(expectedRom, found);
    }

    [Fact]
    public void GameCubeMatcher_FindRomOld_ClosesFileHandleOnNonGameCubeFile()
    {
        var nonGcBytes = new byte[0x100];
        Array.Fill(nonGcBytes, (byte)0xAA);
        var path = WriteTempFile("not_a_gc_game.ISO", nonGcBytes);

        var (system, dict, _) = CreateSystemWithRom(GameSystemType.GameCube, "00000000000000000000000000000000");
        var matcher = new GameCubeMatcher(system, dict, "");

        var (found, files) = matcher.FindRom(new FileInfo(path));

        Assert.Null(found);
        Assert.Empty(files);

        // Must be able to open exclusively and delete immediately (no leaked handle)
        using (var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.True(exclusive.Length == nonGcBytes.Length);
        }

        File.Delete(path);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Md5Matcher_SharedMatcherCache_ReusesCachedHashAcrossSystemsWithinScan()
    {
        var path = WriteTempFile("shared.bin", [1, 2, 3, 4]);
        var updatedContent = new byte[] { 5, 6, 7, 8 };
        var updatedHash = Convert.ToHexStringLower(MD5.HashData(updatedContent));

        var (arcadiaSystem, arcadiaDict, _) = CreateSystemWithRom(GameSystemType.Arcadia2001, updatedHash);
        var (channelFSystem, channelFDict, expectedChannelFRom) =
            CreateSystemWithRom(GameSystemType.FairchildChannelF, updatedHash);

        var scanCache = new MatcherCache();
        var firstMatcher = new Md5Matcher(arcadiaSystem, arcadiaDict, scanCache);
        var (firstResult, _) = firstMatcher.FindRom(new FileInfo(path));
        Assert.Null(firstResult);
        Assert.True(scanCache.Md5Hashes.ContainsKey(path));

        // Overwrite file: a matcher sharing the same scan cache must reuse the cached hash
        File.WriteAllBytes(path, updatedContent);
        var secondMatcherSameScan = new Md5Matcher(channelFSystem, channelFDict, scanCache);
        var (sameScanResult, _) = secondMatcherSameScan.FindRom(new FileInfo(path));
        Assert.Null(sameScanResult);

        // A new scan cache must re-hash and match the updated file
        var newScanCache = new MatcherCache();
        var matcherNewScan = new Md5Matcher(channelFSystem, channelFDict, newScanCache);
        var (newScanResult, _) = matcherNewScan.FindRom(new FileInfo(path));
        Assert.Same(expectedChannelFRom, newScanResult);
    }

    [Fact]
    public void ArchiveInnerExtensionCache_SharedMatcherCache_ReusesCachedExtensionAcrossSystemsWithinScan()
    {
        var romBytes = Encoding.ASCII.GetBytes("GB_ROM_CONTENT");
        var expectedHash = Convert.ToHexStringLower(MD5.HashData(romBytes));
        var path = WriteTempZip("shared_archive.zip", "wrong.txt", romBytes);

        var (atariSystem, atariDict, _) = CreateSystemWithRom(GameSystemType.Atari2600, expectedHash);
        var (gbSystem, gbDict, expectedGbRom) = CreateSystemWithRom(GameSystemType.GameBoy, expectedHash);

        var scanCache = new MatcherCache();
        var firstMatcher = new Md5Matcher(atariSystem, atariDict, scanCache);
        var (firstResult, _) = firstMatcher.FindRom(new FileInfo(path));
        Assert.Null(firstResult);
        Assert.Equal(".txt", scanCache.ArchiveInnerExtensions[path]);

        // Replace zip contents: a matcher sharing the same scan cache must reuse the cached inner extension
        File.Delete(path);
        WriteTempZip("shared_archive.zip", "game.gb", romBytes);

        var secondMatcherSameScan = new Md5Matcher(gbSystem, gbDict, scanCache);
        var (sameScanResult, _) = secondMatcherSameScan.FindRom(new FileInfo(path));
        Assert.Null(sameScanResult);

        // A new scan cache must inspect the updated archive and match
        var newScanCache = new MatcherCache();
        var matcherNewScan = new Md5Matcher(gbSystem, gbDict, newScanCache);
        var (newScanResult, _) = matcherNewScan.FindRom(new FileInfo(path));
        Assert.Same(expectedGbRom, newScanResult);
    }

    [Fact]
    public void MatcherFactory_PassesSharedMatcherCacheAcrossCreatedMatchers()
    {
        var path = WriteTempFile("factory_shared.bin", [10, 20, 30, 40]);
        var updatedContent = new byte[] { 50, 60, 70, 80 };
        var updatedHash = Convert.ToHexStringLower(MD5.HashData(updatedContent));

        var (arcadiaSystem, arcadiaDict, _) = CreateSystemWithRom(GameSystemType.Arcadia2001, updatedHash);
        var (channelFSystem, channelFDict, expectedChannelFRom) =
            CreateSystemWithRom(GameSystemType.FairchildChannelF, updatedHash);

        var factory = new MatcherFactory();
        var settings = new RetroHunterSettings();
        var sharedCache = new MatcherCache();

        var firstMatcher = factory.CreateMatcher(arcadiaDict, arcadiaSystem, settings, sharedCache);
        Assert.Null(firstMatcher.FindRom(new FileInfo(path)).Item1);
        Assert.True(sharedCache.Md5Hashes.ContainsKey(path));

        File.WriteAllBytes(path, updatedContent);

        var secondMatcher = factory.CreateMatcher(channelFDict, channelFSystem, settings, sharedCache);
        Assert.Null(secondMatcher.FindRom(new FileInfo(path)).Item1);

        var freshMatcher = factory.CreateMatcher(channelFDict, channelFSystem, settings, new MatcherCache());
        Assert.Same(expectedChannelFRom, freshMatcher.FindRom(new FileInfo(path)).Item1);
    }
}