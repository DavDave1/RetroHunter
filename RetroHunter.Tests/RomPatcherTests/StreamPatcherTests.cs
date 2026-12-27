using System.Buffers.Binary;
using System.IO.Hashing;
using System.Text;
using RomPatcher;

namespace RetroHunter.Tests.RomPatcherTests;

public class StreamPatcherTests
{
    [Fact]
    public async Task ApplyPatch_SourceRead_CopiesMatchingPositionsFromSource()
    {
        var sourceData = Encoding.ASCII.GetBytes("RETROHUNTER-1234");
        var expectedTarget = Encoding.ASCII.GetBytes("RETROHUNTER");

        using var patch = BuildBpsPatch(
            (ulong)sourceData.Length,
            (ulong)expectedTarget.Length,
            "source-read",
            actions => WriteActionHeader(actions, 0, (ulong)expectedTarget.Length),
            Crc32.HashToUInt32(sourceData),
            Crc32.HashToUInt32(expectedTarget));
        using var source = new MemoryStream(sourceData);
        using var target = new MemoryStream();

        var patcher = new Patcher(patch, source, target, leaveOpen: true);
        var actualCrc = await patcher.ApplyPatch();

        Assert.Equal(Crc32.HashToUInt32(expectedTarget), actualCrc);
        Assert.Equal(0, target.Position);
        Assert.Equal(expectedTarget, target.ToArray());
    }

    [Fact]
    public async Task ApplyPatch_TargetRead_WritesLiteralBytesToTarget()
    {
        var sourceData = Encoding.ASCII.GetBytes("IGNORED");
        var expectedTarget = Encoding.ASCII.GetBytes("LITERAL PAYLOAD!");

        using var patch = BuildBpsPatch(
            (ulong)sourceData.Length,
            (ulong)expectedTarget.Length,
            "target-read",
            actions =>
            {
                WriteActionHeader(actions, 1, (ulong)expectedTarget.Length);
                actions.Write(expectedTarget);
            },
            Crc32.HashToUInt32(sourceData),
            Crc32.HashToUInt32(expectedTarget));
        using var source = new MemoryStream(sourceData);
        using var target = new MemoryStream();

        var patcher = new Patcher(patch, source, target, leaveOpen: true);
        var actualCrc = await patcher.ApplyPatch();

        Assert.Equal(Crc32.HashToUInt32(expectedTarget), actualCrc);
        Assert.Equal(expectedTarget, target.ToArray());
    }

    [Fact]
    public async Task ApplyPatch_SourceCopy_SupportsPositiveAndNegativeRelativeOffsets()
    {
        var sourceData = Encoding.ASCII.GetBytes("0123456789ABCDEF");
        // First copy "CDEF" (offset +12 -> rel becomes 16), then jump back to "4567" (offset -12 -> rel becomes 8), then "01" (offset -8 -> rel becomes 2).
        var expectedTarget = Encoding.ASCII.GetBytes("CDEF456701");

        using var patch = BuildBpsPatch(
            (ulong)sourceData.Length,
            (ulong)expectedTarget.Length,
            "source-copy",
            actions =>
            {
                WriteActionHeader(actions, 2, 4);
                WriteOffset(actions, 12);

                WriteActionHeader(actions, 2, 4);
                WriteOffset(actions, -12);

                WriteActionHeader(actions, 2, 2);
                WriteOffset(actions, -8);
            },
            Crc32.HashToUInt32(sourceData),
            Crc32.HashToUInt32(expectedTarget));
        using var source = new MemoryStream(sourceData);
        using var target = new MemoryStream();

        var patcher = new Patcher(patch, source, target, leaveOpen: true);
        var actualCrc = await patcher.ApplyPatch();

        Assert.Equal(Crc32.HashToUInt32(expectedTarget), actualCrc);
        Assert.Equal(expectedTarget, target.ToArray());
    }

    [Fact]
    public async Task ApplyPatch_TargetCopy_NonOverlappingSequence()
    {
        var sourceData = Array.Empty<byte>();
        var expectedTarget = Encoding.ASCII.GetBytes("ABCD-ABCD");

        using var patch = BuildBpsPatch(
            0,
            (ulong)expectedTarget.Length,
            "target-copy-non-overlap",
            actions =>
            {
                WriteActionHeader(actions, 1, 5);
                actions.Write(Encoding.ASCII.GetBytes("ABCD-"));

                WriteActionHeader(actions, 3, 4);
                WriteOffset(actions, 0);
            },
            Crc32.HashToUInt32(sourceData),
            Crc32.HashToUInt32(expectedTarget));
        using var source = new MemoryStream(sourceData);
        using var target = new MemoryStream();

        var patcher = new Patcher(patch, source, target, leaveOpen: true);
        var actualCrc = await patcher.ApplyPatch();

        Assert.Equal(Crc32.HashToUInt32(expectedTarget), actualCrc);
        Assert.Equal(expectedTarget, target.ToArray());
    }

    [Fact]
    public async Task ApplyPatch_TargetCopy_RleSingleByteOverlapAcrossMultipleChunks()
    {
        const byte fillByte = 0x5A;
        const int repeatCount = 20_000;
        var sourceData = new byte[] { 0x01, 0x02 };
        var expectedTarget = new byte[1 + repeatCount];
        Array.Fill(expectedTarget, fillByte);

        using var patch = BuildBpsPatch(
            (ulong)sourceData.Length,
            (ulong)expectedTarget.Length,
            "target-copy-rle",
            actions =>
            {
                WriteActionHeader(actions, 1, 1);
                actions.WriteByte(fillByte);

                WriteActionHeader(actions, 3, repeatCount);
                WriteOffset(actions, 0);
            },
            Crc32.HashToUInt32(sourceData),
            Crc32.HashToUInt32(expectedTarget));
        using var source = new MemoryStream(sourceData);
        using var target = new MemoryStream();

        var patcher = new Patcher(patch, source, target, leaveOpen: true);
        var actualCrc = await patcher.ApplyPatch();

        Assert.Equal(Crc32.HashToUInt32(expectedTarget), actualCrc);
        Assert.Equal(expectedTarget, target.ToArray());
    }

    [Fact]
    public async Task ApplyPatch_TargetCopy_OverlappingMultiBytePattern()
    {
        var sourceData = Array.Empty<byte>();
        var expectedTarget = Encoding.ASCII.GetBytes("XYZXYZXYZX");

        using var patch = BuildBpsPatch(
            0,
            (ulong)expectedTarget.Length,
            "target-copy-pattern",
            actions =>
            {
                WriteActionHeader(actions, 1, 3);
                actions.Write(Encoding.ASCII.GetBytes("XYZ"));

                WriteActionHeader(actions, 3, 7);
                WriteOffset(actions, 0);
            },
            Crc32.HashToUInt32(sourceData),
            Crc32.HashToUInt32(expectedTarget));
        using var source = new MemoryStream(sourceData);
        using var target = new MemoryStream();

        var patcher = new Patcher(patch, source, target, leaveOpen: true);
        var actualCrc = await patcher.ApplyPatch();

        Assert.Equal(Crc32.HashToUInt32(expectedTarget), actualCrc);
        Assert.Equal(expectedTarget, target.ToArray());
    }

    [Fact]
    public async Task ApplyPatch_AllFourActionsCombined_ProducesExpectedOutput()
    {
        var sourceData = Encoding.ASCII.GetBytes("HELLO WORLD!");
        // SourceRead("HELLO ") -> TargetRead("BPS!") -> SourceCopy("!") -> TargetCopy("!!!!")
        var expectedTarget = Encoding.ASCII.GetBytes("HELLO BPS!!!!!");

        using var patch = BuildBpsPatch(
            (ulong)sourceData.Length,
            (ulong)expectedTarget.Length,
            "all-actions",
            actions =>
            {
                WriteActionHeader(actions, 0, 6); // "HELLO "
                WriteActionHeader(actions, 1, 4); // "BPS!"
                actions.Write(Encoding.ASCII.GetBytes("BPS!"));
                WriteActionHeader(actions, 2, 1); // "!" from source index 11
                WriteOffset(actions, 11);
                WriteActionHeader(actions, 3, 3); // "!!!" from target index 10
                WriteOffset(actions, 10);
            },
            Crc32.HashToUInt32(sourceData),
            Crc32.HashToUInt32(expectedTarget));
        using var source = new MemoryStream(sourceData);
        using var target = new MemoryStream();

        var patcher = new Patcher(patch, source, target, leaveOpen: true);
        var actualCrc = await patcher.ApplyPatch();

        Assert.Equal(Crc32.HashToUInt32(expectedTarget), actualCrc);
        Assert.Equal(0, target.Position);
        Assert.Equal(expectedTarget, target.ToArray());
    }

    [Fact]
    public async Task BpsCreate_InvalidMagicHeader_ThrowsArgumentExceptionWithPatchName()
    {
        using var invalidStream = new MemoryStream(Encoding.ASCII.GetBytes("IPS\x00\x00\x00\x00\x00\x00\x00\x00\x00\x00\x00\x00\x00"));

        var ex = await Assert.ThrowsAsync<ArgumentException>(
            () => Bps.Create(invalidStream, leaveOpen: true, patchName: "bad.bps"));

        Assert.Equal("bad.bps", ex.ParamName);
        Assert.True(invalidStream.CanRead);
    }

    [Fact]
    public async Task BpsCreate_InvalidMagicHeader_WithLeaveOpenFalseDisposesStream()
    {
        var invalidStream = new MemoryStream(Encoding.ASCII.GetBytes("NOPE123456789012"));

        var ex = await Assert.ThrowsAsync<ArgumentException>(
            () => Bps.Create(invalidStream, leaveOpen: false));

        Assert.Equal("<stream>", ex.ParamName);
        Assert.False(invalidStream.CanRead);
    }

    [Fact]
    public async Task ApplyPatch_InvalidPatchChecksum_ThrowsArgumentException()
    {
        var sourceData = Encoding.ASCII.GetBytes("SOURCE");
        var targetData = Encoding.ASCII.GetBytes("TARGET");

        using var patch = BuildBpsPatch(
            (ulong)sourceData.Length,
            (ulong)targetData.Length,
            "",
            actions =>
            {
                WriteActionHeader(actions, 1, (ulong)targetData.Length);
                actions.Write(targetData);
            },
            Crc32.HashToUInt32(sourceData),
            Crc32.HashToUInt32(targetData));

        var bytes = patch.ToArray();
        bytes[^1] ^= 0xFF; // Corrupt patch CRC32
        using var corruptedPatch = new MemoryStream(bytes);
        using var source = new MemoryStream(sourceData);
        using var target = new MemoryStream();

        var patcher = new Patcher(corruptedPatch, source, target, leaveOpen: true);

        await Assert.ThrowsAsync<ArgumentException>(() => patcher.ApplyPatch());
        Assert.Equal(0, target.Length);
    }

    [Fact]
    public async Task ApplyPatch_SourceCrcMismatch_ThrowsArgumentException()
    {
        var expectedSource = Encoding.ASCII.GetBytes("EXPECTED");
        var wrongSource = Encoding.ASCII.GetBytes("MISMATCH");
        var targetData = Encoding.ASCII.GetBytes("OUT");

        using var patch = BuildBpsPatch(
            (ulong)expectedSource.Length,
            (ulong)targetData.Length,
            "",
            actions =>
            {
                WriteActionHeader(actions, 1, (ulong)targetData.Length);
                actions.Write(targetData);
            },
            Crc32.HashToUInt32(expectedSource),
            Crc32.HashToUInt32(targetData));
        using var source = new MemoryStream(wrongSource);
        using var target = new MemoryStream();

        var patcher = new Patcher(patch, source, target, leaveOpen: true);

        await Assert.ThrowsAsync<ArgumentException>(() => patcher.ApplyPatch());
        Assert.Equal(0, target.Length);
    }

    [Fact]
    public async Task ApplyPatch_TargetCrcMismatch_ThrowsPatchException()
    {
        var sourceData = Encoding.ASCII.GetBytes("SRC");
        var targetData = Encoding.ASCII.GetBytes("TGT");
        var sourceCrc = Crc32.HashToUInt32(sourceData);
        var wrongTargetCrc = Crc32.HashToUInt32(targetData) ^ 0xFFFFFFFF;

        using var patch = BuildBpsPatch(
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
        using var source = new MemoryStream(sourceData);
        using var target = new MemoryStream();

        var patcher = new Patcher(patch, source, target, leaveOpen: true);

        await Assert.ThrowsAsync<PatchException>(() => patcher.ApplyPatch());
        Assert.True(patch.CanRead);
        Assert.True(source.CanRead);
        Assert.True(target.CanRead);
    }

    [Fact]
    public async Task BpsCreate_TruncatedHeader_ThrowsEndOfStreamException()
    {
        using var emptyStream = new MemoryStream();
        await Assert.ThrowsAsync<EndOfStreamException>(() => Bps.Create(emptyStream, leaveOpen: true));

        using var shortMagic = new MemoryStream(Encoding.ASCII.GetBytes("BP"));
        await Assert.ThrowsAsync<EndOfStreamException>(() => Bps.Create(shortMagic, leaveOpen: true));

        using var truncatedVln = new MemoryStream([(byte)'B', (byte)'P', (byte)'S', (byte)'1', 0x01, 0x02]);
        await Assert.ThrowsAsync<EndOfStreamException>(() => Bps.Create(truncatedVln, leaveOpen: true));

        using var truncatedFooter = new MemoryStream();
        truncatedFooter.Write(Encoding.ASCII.GetBytes("BPS1"));
        WriteNumber(truncatedFooter, 0);
        WriteNumber(truncatedFooter, 0);
        WriteNumber(truncatedFooter, 0);
        truncatedFooter.Write(new byte[8]); // < 12 bytes footer
        truncatedFooter.Position = 0;
        await Assert.ThrowsAsync<EndOfStreamException>(() => Bps.Create(truncatedFooter, leaveOpen: true));
    }

    [Fact]
    public async Task BpsNext_TruncatedActionData_ThrowsEndOfStreamException()
    {
        using var truncatedAction = new MemoryStream();
        truncatedAction.Write(Encoding.ASCII.GetBytes("BPS1"));
        WriteNumber(truncatedAction, 0);
        WriteNumber(truncatedAction, 100);
        WriteNumber(truncatedAction, 0);
        WriteActionHeader(truncatedAction, 1, 100); // TargetRead claiming 100 bytes
        truncatedAction.Write(new byte[5]); // Only 5 bytes before 12-byte footer
        truncatedAction.Write(new byte[12]);
        truncatedAction.Position = 0;

        using var bps = await Bps.Create(truncatedAction, leaveOpen: true);
        Assert.True(bps.HasNext());
        await Assert.ThrowsAsync<EndOfStreamException>(() => bps.Next());
    }

    [Fact]
    public async Task GetSourceCrc32_Stream_ReturnsSourceCrcAndRewindsWithoutClosingStream()
    {
        var sourceData = Encoding.ASCII.GetBytes("CHECK-MY-CRC");
        var targetData = Encoding.ASCII.GetBytes("PATCHED-CRC!");
        var expectedSourceCrc = Crc32.HashToUInt32(sourceData);
        var expectedTargetCrc = Crc32.HashToUInt32(targetData);

        using var patch = BuildBpsPatch(
            (ulong)sourceData.Length,
            (ulong)targetData.Length,
            "crc-check",
            actions =>
            {
                WriteActionHeader(actions, 1, (ulong)targetData.Length);
                actions.Write(targetData);
            },
            expectedSourceCrc,
            expectedTargetCrc);

        // Position at the end to verify GetSourceCrc32 rewinds before and after reading.
        patch.Position = patch.Length;

        var actualSourceCrc = await Patcher.GetSourceCrc32(patch);

        Assert.Equal(expectedSourceCrc, actualSourceCrc);
        Assert.True(patch.CanRead);
        Assert.Equal(0, patch.Position);

        // Verify the same stream can be immediately used to apply the patch.
        using var source = new MemoryStream(sourceData);
        using var target = new MemoryStream();
        var patcher = new Patcher(patch, source, target, leaveOpen: true);
        Assert.Equal(expectedTargetCrc, await patcher.ApplyPatch());
        Assert.Equal(targetData, target.ToArray());
    }

    [Fact]
    public async Task BpsDispose_RespectsLeaveOpenFlag()
    {
        var keptOpen = BuildBpsPatch(0, 0, "", _ => { }, 0, 0);
        using (var bps = await Bps.Create(keptOpen, leaveOpen: true))
        {
            Assert.True(bps.IsValid());
        }

        Assert.True(keptOpen.CanRead);
        keptOpen.Dispose();

        var closed = BuildBpsPatch(0, 0, "", _ => { }, 0, 0);
        using (var bps = await Bps.Create(closed, leaveOpen: false))
        {
            Assert.True(bps.IsValid());
        }

        Assert.False(closed.CanRead);
    }

    [Fact]
    public async Task Patcher_LeaveOpenControlsPatchStreamLifetime()
    {
        var sourceData = Encoding.ASCII.GetBytes("ABC");
        var targetData = Encoding.ASCII.GetBytes("XYZ");
        var sourceCrc = Crc32.HashToUInt32(sourceData);
        var targetCrc = Crc32.HashToUInt32(targetData);

        using (var patch = BuildBpsPatch(
                   (ulong)sourceData.Length,
                   (ulong)targetData.Length,
                   "",
                   actions =>
                   {
                       WriteActionHeader(actions, 1, (ulong)targetData.Length);
                       actions.Write(targetData);
                   },
                   sourceCrc,
                   targetCrc))
        using (var source = new MemoryStream(sourceData))
        using (var target = new MemoryStream())
        {
            var patcher = new Patcher(patch, source, target, leaveOpen: true);
            Assert.Equal(targetCrc, await patcher.ApplyPatch());
            Assert.True(patch.CanRead);
            Assert.True(source.CanRead);
            Assert.True(target.CanRead);
        }

        var disposablePatch = BuildBpsPatch(
            (ulong)sourceData.Length,
            (ulong)targetData.Length,
            "",
            actions =>
            {
                WriteActionHeader(actions, 1, (ulong)targetData.Length);
                actions.Write(targetData);
            },
            sourceCrc,
            targetCrc);
        using (var source = new MemoryStream(sourceData))
        using (var target = new MemoryStream())
        {
            var patcher = new Patcher(disposablePatch, source, target, leaveOpen: false);
            Assert.Equal(targetCrc, await patcher.ApplyPatch());
            Assert.False(disposablePatch.CanRead);
            Assert.True(source.CanRead);
            Assert.True(target.CanRead);
        }
    }

    private static MemoryStream BuildBpsPatch(
        ulong sourceSize,
        ulong targetSize,
        string metadata,
        Action<Stream> writeActions,
        uint sourceCrc,
        uint targetCrc)
    {
        var metadataBytes = Encoding.UTF8.GetBytes(metadata);
        var ms = new MemoryStream();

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

        ms.Position = 0;
        return ms;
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