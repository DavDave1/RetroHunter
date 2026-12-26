using System.Buffers.Binary;
using System.IO.Hashing;
using System.Text;
using RomPatcher;

namespace RetroHunter.Tests.RomPatcherTests;

public class BpsBugFixTests : IDisposable
{
    private readonly string _tempDir;

    public BpsBugFixTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"retrohunter-bps-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public async Task ApplyPatch_ValidBpsPatch_WritesExpectedTargetAndReturnsCrc32()
    {
        var sourceData = Encoding.ASCII.GetBytes("HELLO WORLD!");
        // Target: "HELLO RETRO!" -> SourceRead(6), TargetRead("RETRO"), SourceCopy(1, offset=+11)
        var expectedTarget = Encoding.ASCII.GetBytes("HELLO RETRO!");

        var sourceCrc = Crc32.HashToUInt32(sourceData);
        var targetCrc = Crc32.HashToUInt32(expectedTarget);

        var patchPath = WriteBpsPatch(
            "valid.bps",
            (ulong)sourceData.Length,
            (ulong)expectedTarget.Length,
            "unit-test",
            actions =>
            {
                WriteActionHeader(actions, 0, 6); // SourceRead "HELLO "
                WriteActionHeader(actions, 1, 5); // TargetRead "RETRO"
                actions.Write(Encoding.ASCII.GetBytes("RETRO"));
                WriteActionHeader(actions, 2, 1); // SourceCopy "!" from source offset 11
                WriteOffset(actions, 11);
            },
            sourceCrc,
            targetCrc);

        var targetPath = Path.Combine(_tempDir, "valid_target.bin");
        using var sourceStream = new MemoryStream(sourceData);

        var patcher = new Patcher(patchPath, sourceStream, targetPath);
        var actualCrc = await patcher.ApplyPatch();

        Assert.Equal(targetCrc, actualCrc);
        Assert.True(File.Exists(targetPath));
        Assert.Equal(expectedTarget, await File.ReadAllBytesAsync(targetPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ApplyPatch_LargeRleTargetCopy_RepeatsByteAccurately()
    {
        const byte fillByte = 0xAB;
        const int repeatCount = 20_000; // Larger than TargetCopyAction's 8192-byte chunk buffer
        var sourceData = new byte[] { 0x00, 0x01, 0x02, 0x03 };
        var expectedTarget = new byte[1 + repeatCount];
        Array.Fill(expectedTarget, fillByte);

        var sourceCrc = Crc32.HashToUInt32(sourceData);
        var targetCrc = Crc32.HashToUInt32(expectedTarget);

        var patchPath = WriteBpsPatch(
            "rle.bps",
            (ulong)sourceData.Length,
            (ulong)expectedTarget.Length,
            "",
            actions =>
            {
                WriteActionHeader(actions, 1, 1); // TargetRead seed byte
                actions.WriteByte(fillByte);
                WriteActionHeader(actions, 3, repeatCount); // TargetCopy from offset 0
                WriteOffset(actions, 0);
            },
            sourceCrc,
            targetCrc);

        var targetPath = Path.Combine(_tempDir, "rle_target.bin");
        using var sourceStream = new MemoryStream(sourceData);

        var patcher = new Patcher(patchPath, sourceStream, targetPath);
        var actualCrc = await patcher.ApplyPatch();

        Assert.Equal(targetCrc, actualCrc);
        Assert.Equal(expectedTarget, await File.ReadAllBytesAsync(targetPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task BpsCreate_TruncatedVlnHeader_ThrowsEndOfStreamException()
    {
        var patchPath = Path.Combine(_tempDir, "truncated_header.bps");
        // "BPS1" followed by unterminated variable-length integer bytes (MSB clear)
        await File.WriteAllBytesAsync(patchPath, [(byte)'B', (byte)'P', (byte)'S', (byte)'1', 0x01, 0x02], TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<EndOfStreamException>(() => Bps.Create(patchPath));
    }

    [Fact]
    public async Task BpsCreate_TruncatedFooter_ThrowsEndOfStreamException()
    {
        var patchPath = Path.Combine(_tempDir, "truncated_footer.bps");
        using (var ms = new MemoryStream())
        {
            ms.Write(Encoding.ASCII.GetBytes("BPS1"));
            WriteNumber(ms, 0); // sourceSize
            WriteNumber(ms, 0); // targetSize
            WriteNumber(ms, 0); // metadataSize
            ms.Write(new byte[4]); // Incomplete footer (< 12 bytes)
            await File.WriteAllBytesAsync(patchPath, ms.ToArray(), TestContext.Current.CancellationToken);
        }

        await Assert.ThrowsAsync<EndOfStreamException>(() => Bps.Create(patchPath));
    }

    [Fact]
    public async Task BpsNext_UnterminatedVlnReachesEof_ThrowsEndOfStreamException()
    {
        var patchPath = Path.Combine(_tempDir, "truncated_action.bps");
        using (var ms = new MemoryStream())
        {
            ms.Write(Encoding.ASCII.GetBytes("BPS1"));
            WriteNumber(ms, 0); // sourceSize
            WriteNumber(ms, 0); // targetSize
            WriteNumber(ms, 0); // metadataSize
            ms.WriteByte(0x00); // Action byte with MSB clear
            ms.Write(new byte[12]); // Footer bytes also with MSB clear so DecodeNumber hits EOF
            await File.WriteAllBytesAsync(patchPath, ms.ToArray(), TestContext.Current.CancellationToken);
        }

        using var bps = await Bps.Create(patchPath);
        Assert.True(bps.HasNext());

        await Assert.ThrowsAsync<EndOfStreamException>(() => bps.Next());
    }

    [Fact]
    public async Task BpsCreate_ReadsFooterChecksumsAsLittleEndian()
    {
        const uint expectedSourceCrc = 0x12345678;
        const uint expectedTargetCrc = 0x9ABCDEF0;

        var patchPath = WriteBpsPatch(
            "endian.bps",
            0,
            0,
            "",
            _ => { },
            expectedSourceCrc,
            expectedTargetCrc);

        using var bps = await Bps.Create(patchPath);

        Assert.True(bps.IsValid());
        Assert.Equal(expectedSourceCrc, bps.SourceChecksum);
        Assert.Equal(expectedTargetCrc, bps.TargetChecksum);
    }

    [Fact]
    public async Task ApplyPatch_TargetChecksumMismatch_DeletesTargetAndThrowsPatchException()
    {
        var sourceData = Encoding.ASCII.GetBytes("ABCDEFGH");
        var targetData = Encoding.ASCII.GetBytes("WXYZ1234");
        var sourceCrc = Crc32.HashToUInt32(sourceData);
        var wrongTargetCrc = Crc32.HashToUInt32(targetData) ^ 0xFFFFFFFF;

        var patchPath = WriteBpsPatch(
            "mismatch.bps",
            (ulong)sourceData.Length,
            (ulong)targetData.Length,
            "",
            actions =>
            {
                WriteActionHeader(actions, 1, (ulong)targetData.Length);
                actions.Write(targetData);
            },
            sourceCrc,
            wrongTargetCrc);

        var targetPath = Path.Combine(_tempDir, "mismatch_target.bin");
        using var sourceStream = new MemoryStream(sourceData);

        var patcher = new Patcher(patchPath, sourceStream, targetPath);

        await Assert.ThrowsAsync<PatchException>(() => patcher.ApplyPatch());
        Assert.False(File.Exists(targetPath));
    }

    [Fact]
    public async Task BpsIsValid_LargeMultiChunkPatch_StreamsCrc32Accurately()
    {
        // Larger than Bps.ChecksumBufferSize (81920 bytes) to exercise multi-chunk CRC32 streaming.
        var payload = new byte[100_000];
        for (var i = 0; i < payload.Length; i++)
            payload[i] = (byte)(i % 251);

        var sourceData = Array.Empty<byte>();
        var patchPath = WriteBpsPatch(
            "large.bps",
            0,
            (ulong)payload.Length,
            "",
            actions =>
            {
                WriteActionHeader(actions, 1, (ulong)payload.Length);
                actions.Write(payload);
            },
            Crc32.HashToUInt32(sourceData),
            Crc32.HashToUInt32(payload));

        using (var bps = await Bps.Create(patchPath))
        {
            Assert.True(bps.IsValid());
        }

        // Corrupt one byte in the payload and confirm IsValid detects it.
        var bytes = await File.ReadAllBytesAsync(patchPath, TestContext.Current.CancellationToken);
        bytes[bytes.Length / 2] ^= 0xFF;
        await File.WriteAllBytesAsync(patchPath, bytes, TestContext.Current.CancellationToken);

        using (var corruptedBps = await Bps.Create(patchPath))
        {
            Assert.False(corruptedBps.IsValid());
        }
    }

    private string WriteBpsPatch(
        string fileName,
        ulong sourceSize,
        ulong targetSize,
        string metadata,
        Action<Stream> writeActions,
        uint sourceCrc,
        uint targetCrc)
    {
        var path = Path.Combine(_tempDir, fileName);
        var metadataBytes = Encoding.UTF8.GetBytes(metadata);

        using var ms = new MemoryStream();
        ms.Write(Encoding.ASCII.GetBytes("BPS1"));
        WriteNumber(ms, sourceSize);
        WriteNumber(ms, targetSize);
        WriteNumber(ms, (ulong)metadataBytes.Length);
        ms.Write(metadataBytes);

        writeActions(ms);

        Span<byte> u32 = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(u32, sourceCrc);
        ms.Write(u32);
        BinaryPrimitives.WriteUInt32LittleEndian(u32, targetCrc);
        ms.Write(u32);

        var patchCrc = Crc32.HashToUInt32(ms.ToArray());
        BinaryPrimitives.WriteUInt32LittleEndian(u32, patchCrc);
        ms.Write(u32);

        File.WriteAllBytes(path, ms.ToArray());
        return path;
    }

    private static void WriteActionHeader(Stream stream, ulong commandId, ulong length)
    {
        WriteNumber(stream, ((length - 1) << 2) | commandId);
    }

    private static void WriteOffset(Stream stream, long offset)
    {
        var negative = offset < 0;
        var abs = (ulong)(negative ? -offset : offset);
        WriteNumber(stream, (abs << 1) | (negative ? 1UL : 0UL));
    }

    private static void WriteNumber(Stream stream, ulong data)
    {
        while (true)
        {
            var x = (byte)(data & 0x7f);
            data >>= 7;
            if (data == 0)
            {
                stream.WriteByte((byte)(0x80 | x));
                break;
            }

            stream.WriteByte(x);
            data--;
        }
    }
}
