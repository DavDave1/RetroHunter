using System.IO.Compression;
using System.IO.Hashing;
using RetroHunter.Services;

namespace RetroHunter.Tests.PersistenceTests;

public class RomFileStreamTests : IDisposable
{
    private readonly string _tempDir;

    public RomFileStreamTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"RetroHunterRomFileStreamTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    private string CreateZip(string fileName, string entryName, byte[] payload)
    {
        var zipPath = Path.Combine(_tempDir, fileName);
        using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        var entry = archive.CreateEntry(entryName);
        using var stream = entry.Open();
        stream.Write(payload);
        return zipPath;
    }

    [Fact]
    public async Task GetCrc32_UncompressedLargeFile_StreamsAndMatchesExpectedCrc32()
    {
        var data = new byte[256 * 1024 + 137];
        Random.Shared.NextBytes(data);
        var expectedCrc = Crc32.HashToUInt32(data);

        var filePath = Path.Combine(_tempDir, "large_rom.sfc");
        await File.WriteAllBytesAsync(filePath, data, TestContext.Current.CancellationToken);

        using var romStream = new RomFileStream(filePath);
        var actualCrc = await romStream.GetCrc32();

        Assert.Equal(expectedCrc, actualCrc);
    }

    [Fact]
    public async Task GetCrc32_UncompressedFile_WhenStreamAlreadyAdvanced_RewindsAndComputesCorrectCrc()
    {
        var data = "hello streaming crc32 payload"u8.ToArray();
        var expectedCrc = Crc32.HashToUInt32(data);

        var filePath = Path.Combine(_tempDir, "rom.bin");
        await File.WriteAllBytesAsync(filePath, data, TestContext.Current.CancellationToken);

        using var romStream = new RomFileStream(filePath);
        romStream.Open(RomFileStream.OpenMode.StreamCompressed);
        var partial = new byte[5];
        await romStream.GetStream().ReadExactlyAsync(partial, TestContext.Current.CancellationToken);

        var actualCrc = await romStream.GetCrc32();
        Assert.Equal(expectedCrc, actualCrc);
    }

    [Theory]
    [InlineData("game.zip")]
    [InlineData("game.ZIP")]
    [InlineData("game.Zip")]
    public async Task StreamCompressed_HandlesCaseInsensitiveZipExtensionAndReturnsEntryCrc(string zipFileName)
    {
        var payload = "retro rom bytes inside zip archive"u8.ToArray();
        var expectedEntryCrc = Crc32.HashToUInt32(payload);
        var zipPath = CreateZip(zipFileName, "game.bin", payload);

        var containerCrc = Crc32.HashToUInt32(await File.ReadAllBytesAsync(zipPath, TestContext.Current.CancellationToken));
        Assert.NotEqual(expectedEntryCrc, containerCrc);

        using (var romStream = new RomFileStream(zipPath))
        {
            romStream.Open(RomFileStream.OpenMode.StreamCompressed);
            using var ms = new MemoryStream();
            await romStream.GetStream().CopyToAsync(ms, TestContext.Current.CancellationToken);
            Assert.Equal(payload, ms.ToArray());

            var crc = await romStream.GetCrc32();
            Assert.Equal(expectedEntryCrc, crc);
        }
    }

    [Fact]
    public void ExtractToTempFile_DisposesStreamBeforeDeletingTempFolder_AndDoubleDisposeIsIdempotent()
    {
        var payload = "extracted temp rom content"u8.ToArray();
        var zipPath = CreateZip("extract.ZIP", "extract.gba", payload);

        string tempFolder;
        var romStream = new RomFileStream(zipPath);
        romStream.Open(RomFileStream.OpenMode.ExtractToTempFile);

        var fs = Assert.IsType<FileStream>(romStream.GetStream());
        tempFolder = Path.GetDirectoryName(fs.Name)!;
        Assert.True(Directory.Exists(tempFolder));
        Assert.Equal(payload, File.ReadAllBytes(fs.Name));

        // First Close/Dispose disposes stream before removing temp directory.
        romStream.Close();
        Assert.False(Directory.Exists(tempFolder));

        // Repeated Close/Dispose calls must be safe no-ops.
        romStream.Close();
        romStream.Dispose();
        romStream.Dispose();
        Assert.False(Directory.Exists(tempFolder));
    }

    [Fact]
    public void ExtractToTempFile_ConcurrentOpens_UseDistinctTempDirectories()
    {
        var payload = "shared zip content"u8.ToArray();
        var zipPath = CreateZip("shared.zip", "shared.nes", payload);

        string tempDir1;
        string tempDir2;

        using (var stream1 = new RomFileStream(zipPath))
        using (var stream2 = new RomFileStream(zipPath))
        {
            stream1.Open(RomFileStream.OpenMode.ExtractToTempFile);
            stream2.Open(RomFileStream.OpenMode.ExtractToTempFile);

            tempDir1 = Path.GetDirectoryName(((FileStream)stream1.GetStream()).Name)!;
            tempDir2 = Path.GetDirectoryName(((FileStream)stream2.GetStream()).Name)!;

            Assert.NotEqual(tempDir1, tempDir2);
            Assert.True(Directory.Exists(tempDir1));
            Assert.True(Directory.Exists(tempDir2));
        }

        Assert.False(Directory.Exists(tempDir1));
        Assert.False(Directory.Exists(tempDir2));
    }

    [Fact]
    public void Open_CalledTwiceWhenAlreadyOpen_IsNoOp()
    {
        var filePath = Path.Combine(_tempDir, "single_open.sfc");
        File.WriteAllBytes(filePath, [1, 2, 3, 4]);

        using var romStream = new RomFileStream(filePath);
        romStream.Open(RomFileStream.OpenMode.StreamCompressed);
        var firstStream = romStream.GetStream();

        romStream.Open(RomFileStream.OpenMode.ExtractToTempFile);
        var secondStream = romStream.GetStream();

        Assert.Same(firstStream, secondStream);
    }

    [Fact]
    public void Open_EmptyZip_ThrowsInvalidDataExceptionAndIsDisposable()
    {
        var emptyZipPath = Path.Combine(_tempDir, "empty.zip");
        using (ZipFile.Open(emptyZipPath, ZipArchiveMode.Create))
        {
        }

        using var romStream = new RomFileStream(emptyZipPath);
        Assert.Throws<InvalidDataException>(() => romStream.Open(RomFileStream.OpenMode.ExtractToTempFile));
        romStream.Close();
    }

    [Fact]
    public void Open_ZipWithDirectoryEntryAndFile_SkipsDirectoryAndExtractsFile()
    {
        var payload = "nested file bytes"u8.ToArray();
        var zipPath = Path.Combine(_tempDir, "nested.zip");
        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            archive.CreateEntry("subdir/");
            var entry = archive.CreateEntry("subdir/nested.bin");
            using var s = entry.Open();
            s.Write(payload);
        }

        string tempFolder;
        using (var romStream = new RomFileStream(zipPath))
        {
            romStream.Open(RomFileStream.OpenMode.ExtractToTempFile);
            var fs = Assert.IsType<FileStream>(romStream.GetStream());
            tempFolder = Path.GetDirectoryName(Path.GetDirectoryName(fs.Name)!)!;
            Assert.True(Directory.Exists(tempFolder));

            using var ms = new MemoryStream();
            fs.CopyTo(ms);
            Assert.Equal(payload, ms.ToArray());
        }

        Assert.False(Directory.Exists(tempFolder));
    }
}