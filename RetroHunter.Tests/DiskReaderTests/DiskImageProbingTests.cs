using System.Buffers.Binary;
using System.Text;
using DiskReader;
using DiskReader.IsoFS;
using DiskReader.OperaFS;

namespace RetroHunter.Tests.DiskReaderTests;

public class DiskImageProbingTests : IDisposable
{
    private readonly string _tempDir;

    public DiskImageProbingTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"RetroHunterProbingTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    private (string cuePath, string binPath) WriteFakeCueBin(string baseName, int sectors = 18)
    {
        const int sectorSize = 2048;
        var binFileName = $"{baseName}.bin";
        var binPath = Path.Combine(_tempDir, binFileName);
        File.WriteAllBytes(binPath, new byte[sectors * sectorSize]);

        var cuePath = Path.Combine(_tempDir, $"{baseName}.cue");
        var cueContent =
            $"FILE \"{binFileName}\" BINARY\n" +
            "  TRACK 01 MODE1/2048\n" +
            "    INDEX 01 00:00:00\n";
        File.WriteAllText(cuePath, cueContent);

        return (cuePath, binPath);
    }

    private string WriteMinimalIso(string fileName, string entryName, byte[] entryContent)
    {
        const int sectorSize = 2048;
        const uint totalSectors = 22;
        const uint rootDirSector = 18;
        const uint pathTableLSector = 19;
        const uint pathTableMSector = 20;
        const uint fileSector = 21;

        var image = new byte[totalSectors * sectorSize];

        // Sector 16: Primary Volume Descriptor
        var pvd = image.AsSpan(16 * sectorSize, sectorSize);
        pvd[0] = 0x01;
        "CD001"u8.CopyTo(pvd[1..6]);
        pvd[6] = 0x01;
        Encoding.ASCII.GetBytes("TESTVOL".PadRight(32)).CopyTo(pvd[40..72]);
        WriteBothEndianUInt32(pvd[80..88], totalSectors);
        WriteBothEndianUInt16(pvd[120..124], 1);
        WriteBothEndianUInt16(pvd[124..128], 1);
        WriteBothEndianUInt16(pvd[128..132], sectorSize);
        WriteBothEndianUInt32(pvd[132..140], 10);
        BinaryPrimitives.WriteUInt32LittleEndian(pvd[140..144], pathTableLSector);
        BinaryPrimitives.WriteUInt32BigEndian(pvd[148..152], pathTableMSector);
        WriteDirectoryRecord(pvd[156..190], rootDirSector, sectorSize, isDirectory: true, [0x00]);
        pvd[881] = 0x01;

        // Sector 17: Volume Descriptor Set Terminator
        var term = image.AsSpan(17 * sectorSize, sectorSize);
        term[0] = 0xFF;
        "CD001"u8.CopyTo(term[1..6]);
        term[6] = 0x01;

        // Sector 18: Root Directory
        var root = image.AsSpan((int)rootDirSector * sectorSize, sectorSize);
        var offset = WriteDirectoryRecord(root, rootDirSector, sectorSize, isDirectory: true, [0x00]);
        offset += WriteDirectoryRecord(root[offset..], rootDirSector, sectorSize, isDirectory: true, [0x01]);
        var entryId = Encoding.ASCII.GetBytes($"{entryName};1");
        WriteDirectoryRecord(root[offset..], fileSector, (uint)entryContent.Length, isDirectory: false, entryId);

        // Sector 19: Type-L Path Table
        var pathL = image.AsSpan((int)pathTableLSector * sectorSize, sectorSize);
        pathL[0] = 1;
        pathL[1] = 0;
        BinaryPrimitives.WriteUInt32LittleEndian(pathL[2..6], rootDirSector);
        BinaryPrimitives.WriteUInt16LittleEndian(pathL[6..8], 1);
        pathL[8] = 0;

        // Sector 20: Type-M Path Table
        var pathM = image.AsSpan((int)pathTableMSector * sectorSize, sectorSize);
        pathM[0] = 1;
        pathM[1] = 0;
        BinaryPrimitives.WriteUInt32BigEndian(pathM[2..6], rootDirSector);
        BinaryPrimitives.WriteUInt16BigEndian(pathM[6..8], 1);
        pathM[8] = 0;

        // Sector 21: File payload
        entryContent.CopyTo(image.AsSpan((int)fileSector * sectorSize, entryContent.Length));

        var isoPath = Path.Combine(_tempDir, fileName);
        File.WriteAllBytes(isoPath, image);
        return isoPath;
    }

    private static void WriteBothEndianUInt32(Span<byte> dest, uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(dest[..4], value);
        BinaryPrimitives.WriteUInt32BigEndian(dest[4..8], value);
    }

    private static void WriteBothEndianUInt16(Span<byte> dest, ushort value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(dest[..2], value);
        BinaryPrimitives.WriteUInt16BigEndian(dest[2..4], value);
    }

    private static int WriteDirectoryRecord(
        Span<byte> dest,
        uint extentLocation,
        uint dataLength,
        bool isDirectory,
        ReadOnlySpan<byte> identifier)
    {
        var recordLength = 33 + identifier.Length;
        if (recordLength % 2 != 0)
            recordLength++;

        dest[0] = (byte)recordLength;
        dest[1] = 0;
        WriteBothEndianUInt32(dest[2..10], extentLocation);
        WriteBothEndianUInt32(dest[10..18], dataLength);
        dest[25] = isDirectory ? (byte)0x02 : (byte)0x00;
        WriteBothEndianUInt16(dest[28..32], 1);
        dest[32] = (byte)identifier.Length;
        identifier.CopyTo(dest[33..]);
        return recordLength;
    }

    private static int CountOpenFileHandles(string filePath)
    {
        if (!OperatingSystem.IsLinux() || !Directory.Exists("/proc/self/fd"))
            return 0;

        var fullPath = Path.GetFullPath(filePath);
        var count = 0;

        foreach (var fd in Directory.EnumerateFileSystemEntries("/proc/self/fd"))
        {
            try
            {
                var target = File.ResolveLinkTarget(fd, false);
                if (target != null && string.Equals(target.FullName, fullPath, StringComparison.Ordinal))
                    count++;
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return count;
    }

    private static void AssertFileReleasedAndDeletable(string filePath)
    {
        if (OperatingSystem.IsLinux())
            Assert.Equal(0, CountOpenFileHandles(filePath));

        using (File.Open(filePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
        }

        File.Delete(filePath);
        Assert.False(File.Exists(filePath));
    }

    [Theory]
    [InlineData("lower.iso")]
    [InlineData("UPPER.ISO")]
    [InlineData("Mixed.Iso")]
    public void DiskImage_IsoExtensionComparison_IsCaseInsensitive(string fileName)
    {
        var expected = Encoding.UTF8.GetBytes("hello iso");
        var isoPath = WriteMinimalIso(fileName, "HELLO.TXT", expected);

        using (var disk = new DiskImage(isoPath))
        {
            if (OperatingSystem.IsLinux())
                Assert.Equal(1, CountOpenFileHandles(isoPath));

            Assert.True(disk.HasFileSystem);
            Assert.Equal([isoPath], disk.GetAllTrackFiles());
            Assert.True(disk.TryReadFile("HELLO.TXT", out var data));
            Assert.Equal(expected, data);
            Assert.Equal(expected, disk.ReadFile("HELLO.TXT"));
            Assert.False(disk.TryReadFile("MISSING.TXT", out var missing));
            Assert.Null(missing);
            Assert.Null(disk.ReadFile("MISSING.TXT"));
            Assert.Equal(IsoDiscReader.SectorSize, disk.GetVolumeHeader().Length);
        }

        AssertFileReleasedAndDeletable(isoPath);
    }

    [Fact]
    public void RawIsoFileSystemProvider_TryCreateOnNonIsoReader_ReturnsNullWithoutDisposingReader()
    {
        var (cuePath, binPath) = WriteFakeCueBin("rawiso_fail");

        using (var reader = DiscReaderFactory.Default.Create(cuePath, DiscReadMode.SkipAudioTracks))
        {
            Assert.Null(RawIsoFileSystemProvider.TryCreate(reader));

            // Reader remains open and usable because the caller owns its lifetime.
            Assert.True(reader.ReadData(0, 0, new byte[2048]));
        }

        AssertFileReleasedAndDeletable(binPath);
    }

    [Fact]
    public void OperaFileSystemProvider_TryCreateOnNonOperaReader_ReturnsNullWithoutDisposingReader()
    {
        var (cuePath, binPath) = WriteFakeCueBin("opera_fail");

        using (var reader = DiscReaderFactory.Default.Create(cuePath, DiscReadMode.SkipAudioTracks))
        {
            Assert.Null(OperaFileSystemProvider.TryCreate(reader));

            // Reader remains open and usable because the caller owns its lifetime.
            Assert.True(reader.ReadData(0, 0, new byte[2048]));
        }

        AssertFileReleasedAndDeletable(binPath);
    }

    [Fact]
    public void RawIsoFileSystemProvider_ConstructorOnNonIsoReader_ThrowsUnsupportedFormatException()
    {
        var (cuePath, binPath) = WriteFakeCueBin("rawiso_ctor_fail");

        using (var reader = DiscReaderFactory.Default.Create(cuePath, DiscReadMode.SkipAudioTracks))
        {
            Assert.Throws<UnsupportedFormatException>(() => new RawIsoFileSystemProvider(reader));
        }

        AssertFileReleasedAndDeletable(binPath);
    }

    [Fact]
    public void OperaFileSystemProvider_ConstructorOnNonOperaReader_ThrowsUnsupportedFormatException()
    {
        var (cuePath, binPath) = WriteFakeCueBin("opera_ctor_fail");

        using (var reader = DiscReaderFactory.Default.Create(cuePath, DiscReadMode.SkipAudioTracks))
        {
            Assert.Throws<UnsupportedFormatException>(() => new OperaFileSystemProvider(reader));
        }

        AssertFileReleasedAndDeletable(binPath);
    }

    [Fact]
    public void DiskImage_ProbingCueBinWithoutFileSystem_OpensOnceAndServesRawWithoutNotImplemented()
    {
        var (cuePath, binPath) = WriteFakeCueBin("probe_raw");

        using (var disk = new DiskImage(cuePath))
        {
            if (OperatingSystem.IsLinux())
                Assert.Equal(1, CountOpenFileHandles(binPath));

            Assert.False(disk.HasFileSystem);
            Assert.Equal([cuePath, binPath], disk.GetAllTrackFiles());
            Assert.False(disk.TryReadFile("ANY.FILE", out var data));
            Assert.Null(data);
            Assert.Null(disk.ReadFile("ANY.FILE"));
            Assert.Equal(2048, disk.GetVolumeHeader().Length);
            Assert.True(disk.ReadDataRaw(new byte[2048], 0, 0));
        }

        AssertFileReleasedAndDeletable(binPath);
    }

    [Fact]
    public void DiskImage_UsesFactoryOnceAndDisposesOwnedReaderDeterministically()
    {
        var fakeReader = new FakeDiscReader();
        var factory = new TrackingDiscReaderFactory(fakeReader);

        var disk = new DiskImage("virtual.cue", DiscReadMode.TreatAudioTracksAsData, factory);

        Assert.Equal(1, factory.CreateCalls);
        Assert.Equal("virtual.cue", factory.LastFilePath);
        Assert.Equal(DiscReadMode.TreatAudioTracksAsData, factory.LastReadMode);
        Assert.False(disk.HasFileSystem);
        Assert.Equal(0, fakeReader.DisposeCount);

        disk.Dispose();
        disk.Dispose();

        Assert.Equal(1, fakeReader.DisposeCount);
    }

    [Fact]
    public void DiskImage_ReadModeOverload_DelegatesToDiscReadModeAndOpensOnce()
    {
        var (cuePath, binPath) = WriteFakeCueBin("readmode_compat");

        using (var disk = new DiskImage(cuePath, DiskImage.ReadMode.TreatAudioTracksAsData))
        {
            if (OperatingSystem.IsLinux())
                Assert.Equal(1, CountOpenFileHandles(binPath));

            Assert.False(disk.HasFileSystem);
            Assert.Equal([cuePath, binPath], disk.GetAllTrackFiles());
        }

        AssertFileReleasedAndDeletable(binPath);
    }

    [Fact]
    public void DiscReaderFactory_UnsupportedExtension_ThrowsUnsupportedFormatExceptionWithoutLegacyName()
    {
        var ex = Assert.Throws<UnsupportedFormatException>(() =>
            DiscReaderFactory.Default.Create("game.unknown", DiscReadMode.SkipAudioTracks));

        Assert.DoesNotContain("OperaFSReader", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void IsoDiscReader_InvalidShortIso_AllowsNonThrowingProbeAndReleasesHandle()
    {
        var isoPath = Path.Combine(_tempDir, "short.iso");
        File.WriteAllBytes(isoPath, new byte[64]);

        using (var disk = new DiskImage(isoPath, DiscReadMode.SkipAudioTracks))
        {
            Assert.False(disk.HasFileSystem);
            Assert.False(disk.TryReadFile("HELLO.TXT", out var data));
            Assert.Null(data);
        }

        AssertFileReleasedAndDeletable(isoPath);
    }

    [Fact]
    public void DiskImage_InterleavedReadDataRawAndReadFileAndGetVolumeHeader_ZeroStateCorruption()
    {
        var expected = Encoding.UTF8.GetBytes("shared reader payload");
        var isoPath = WriteMinimalIso("shared.iso", "DATA.BIN", expected);

        using (var disk = new DiskImage(isoPath))
        {
            Assert.True(disk.HasFileSystem);

            var rawPvd = new byte[IsoDiscReader.SectorSize];
            Assert.True(disk.ReadDataRaw(rawPvd, 16, 0));
            Assert.Equal((byte)0x01, rawPvd[0]);
            Assert.Equal("CD001"u8.ToArray(), rawPvd[1..6]);

            Assert.Equal(expected, disk.ReadFile("DATA.BIN"));

            // Interleave raw reads of a different sector and missing sector before re-reading file & volume header.
            var rawPayload = new byte[expected.Length];
            Assert.True(disk.ReadDataRaw(rawPayload, 21, 0));
            Assert.Equal(expected, rawPayload);
            Assert.False(disk.ReadDataRaw(new byte[IsoDiscReader.SectorSize], 999, 0));

            Assert.Equal(expected, disk.ReadFile("DATA.BIN"));
            Assert.Equal(IsoDiscReader.SectorSize, disk.GetVolumeHeader().Length);
            Assert.Equal(expected, disk.ReadFile("DATA.BIN"));
        }

        AssertFileReleasedAndDeletable(isoPath);
    }

    [Fact]
    public void DiskImage_ReadFileWithBackslashSeparator_SucceedsOnIso()
    {
        var expected = Encoding.UTF8.GetBytes("nested iso payload");
        var isoPath = WriteNestedIso("nested.iso", "PSP_GAME", "PARAM.SFO", expected);

        using (var disk = new DiskImage(isoPath))
        {
            Assert.True(disk.HasFileSystem);
            Assert.True(disk.TryReadFile(@"PSP_GAME\PARAM.SFO", out var backslashData));
            Assert.Equal(expected, backslashData);
            Assert.True(disk.TryReadFile("PSP_GAME/PARAM.SFO", out var slashData));
            Assert.Equal(expected, slashData);
        }

        AssertFileReleasedAndDeletable(isoPath);
    }

    [Fact]
    public void DiskImage_OperaFileSystem_ProbedViaSharedReaderAndInterleavedWithReadDataRaw()
    {
        var sectors = new Dictionary<uint, byte[]>();

        var volumeHeader = new byte[2048];
        byte[] operaSig = [0x01, 0x5A, 0x5A, 0x5A, 0x5A, 0x5A, 0x01];
        operaSig.CopyTo(volumeHeader, 0);
        // Root directory first copy location at offset 100..104 (big-endian uint32)
        BinaryPrimitives.WriteUInt32BigEndian(volumeHeader.AsSpan(100, 4), 2u);
        sectors[0] = volumeHeader;

        var dirSector = new byte[2048];
        var entry = dirSector.AsSpan(20, 72);
        // Flags: file (0x2) | last entry (0x40000000)
        BinaryPrimitives.WriteUInt32BigEndian(entry[..4], 0x40000002u);
        // ByteCount at offset 16..20
        var payload = Encoding.UTF8.GetBytes("3DO!");
        BinaryPrimitives.WriteUInt32BigEndian(entry[16..20], (uint)payload.Length);
        // FileName at offset 32..64
        Encoding.ASCII.GetBytes("LaunchMe").CopyTo(entry[32..64]);
        // CopiesCount = 0 at offset 64..68
        // Offset (sector) = 5 at offset 68..72
        BinaryPrimitives.WriteUInt32BigEndian(entry[68..72], 5u);
        sectors[2] = dirSector;

        var fileSector = new byte[2048];
        payload.CopyTo(fileSector, 0);
        sectors[5] = fileSector;

        var fakeReader = new FakeDiscReader(sectors, frameCount: 6);
        using var disk = new DiskImage(fakeReader);

        Assert.True(disk.HasFileSystem);
        Assert.Equal(VolumeHeaderInfo.HeaderSize, disk.GetVolumeHeader().Length);

        Assert.True(disk.TryReadFile("LaunchMe", out var readPayload));
        Assert.Equal(payload, readPayload);

        var raw = new byte[4];
        Assert.True(disk.ReadDataRaw(raw, 5, 0));
        Assert.Equal(payload, raw);
        Assert.False(disk.ReadDataRaw(raw, 99, 0));

        // Subsequent file read and volume header read remain uncorrupted.
        Assert.Equal(payload, disk.ReadFile("LaunchMe"));
        Assert.Equal(operaSig, disk.GetVolumeHeader()[..operaSig.Length]);
    }

    [Fact]
    public void OperaFileSystemTypes_ParseBigEndianSpanWithoutAllocatingOrReaderIo()
    {
        var headerBytes = new byte[VolumeHeaderInfo.HeaderSize];
        byte[] sig = [0x01, 0x5A, 0x5A, 0x5A, 0x5A, 0x5A, 0x01];
        sig.CopyTo(headerBytes, 0);
        Encoding.UTF8.GetBytes("CommentText").CopyTo(headerBytes, 8);
        Encoding.UTF8.GetBytes("VolumeLabel").CopyTo(headerBytes, 40);
        BinaryPrimitives.WriteUInt32BigEndian(headerBytes.AsSpan(76, 4), 2048u);
        BinaryPrimitives.WriteUInt32BigEndian(headerBytes.AsSpan(80, 4), 1000u);
        BinaryPrimitives.WriteUInt32BigEndian(headerBytes.AsSpan(84, 4), 0x12345678u);
        BinaryPrimitives.WriteUInt32BigEndian(headerBytes.AsSpan(88, 4), 4u);
        BinaryPrimitives.WriteUInt32BigEndian(headerBytes.AsSpan(92, 4), 2048u);
        BinaryPrimitives.WriteUInt32BigEndian(headerBytes.AsSpan(96, 4), 2u);
        BinaryPrimitives.WriteUInt32BigEndian(headerBytes.AsSpan(100, 4), 42u);

        Assert.True(VolumeHeaderInfo.TryParse(headerBytes.AsSpan(), out var volume));
        Assert.Equal("CommentText", volume.Comment);
        Assert.Equal("VolumeLabel", volume.Label);
        Assert.Equal(2048u, volume.BlockSize);
        Assert.Equal(1000u, volume.BlockCount);
        Assert.Equal(0x12345678u, volume.RootDirectoryIdentifier);
        Assert.Equal(4u, volume.RootDirectoryBlocksCount);
        Assert.Equal(2048u, volume.RootDirectoryBlockSize);
        Assert.Equal(2u, volume.RootDirectoryCopiesCount);
        Assert.Equal(42u, volume.RootDirectoryFirstCopyLocation);

        var dirHeaderBytes = new byte[OperaFsDirectoryHeader.HeaderSize];
        BinaryPrimitives.WriteInt32BigEndian(dirHeaderBytes.AsSpan(0, 4), 7);
        BinaryPrimitives.WriteInt32BigEndian(dirHeaderBytes.AsSpan(4, 4), -1);
        BinaryPrimitives.WriteUInt32BigEndian(dirHeaderBytes.AsSpan(8, 4), 0x00000001u);
        BinaryPrimitives.WriteUInt32BigEndian(dirHeaderBytes.AsSpan(12, 4), 512u);
        BinaryPrimitives.WriteUInt32BigEndian(dirHeaderBytes.AsSpan(16, 4), 20u);

        var dirHeader = new OperaFsDirectoryHeader(dirHeaderBytes);
        Assert.Equal(7, dirHeader.NextBlock);
        Assert.Equal(-1, dirHeader.PreviousBlock);
        Assert.Equal(1u, dirHeader.Flags);
        Assert.Equal(512u, dirHeader.DirectoryEndOffset);
        Assert.Equal(20u, dirHeader.DirectoryStartOffset);

        var entryBytes = new byte[OperaFsEntry.EntrySize];
        BinaryPrimitives.WriteUInt32BigEndian(entryBytes.AsSpan(0, 4), 0x40000007u);
        BinaryPrimitives.WriteUInt32BigEndian(entryBytes.AsSpan(4, 4), 0xAABBCCDDu);
        Encoding.ASCII.GetBytes("*dir").CopyTo(entryBytes, 8);
        BinaryPrimitives.WriteUInt32BigEndian(entryBytes.AsSpan(12, 4), 2048u);
        BinaryPrimitives.WriteUInt32BigEndian(entryBytes.AsSpan(16, 4), 4096u);
        BinaryPrimitives.WriteUInt32BigEndian(entryBytes.AsSpan(20, 4), 2u);
        BinaryPrimitives.WriteUInt32BigEndian(entryBytes.AsSpan(24, 4), 1u);
        BinaryPrimitives.WriteUInt32BigEndian(entryBytes.AsSpan(28, 4), 3u);
        Encoding.ASCII.GetBytes("SubDir").CopyTo(entryBytes, 32);
        BinaryPrimitives.WriteUInt32BigEndian(entryBytes.AsSpan(64, 4), 1u);
        BinaryPrimitives.WriteUInt32BigEndian(entryBytes.AsSpan(68, 4), 99u);

        var entry = new OperaFsEntry(entryBytes);
        Assert.True(entry.IsDir());
        Assert.True(entry.IsLastEntry());
        Assert.Equal(0xAABBCCDDu, entry.Identifier);
        Assert.Equal("*dir", entry.EntryType);
        Assert.Equal(2048u, entry.BlockSize);
        Assert.Equal(4096u, entry.ByteCount);
        Assert.Equal(2u, entry.BlockCount);
        Assert.Equal(1u, entry.Burst);
        Assert.Equal(3u, entry.Gap);
        Assert.Equal("SubDir", entry.FileName);
        Assert.Equal(1u, entry.CopiesCount);
        Assert.Equal(99u, entry.Offset);

        var dir = new OperaFsDirectory(dirHeader, [entry]);
        Assert.Single(dir.Entries);
        Assert.Same(dirHeader, dir.Header);
    }

    [Fact]
    public void IsoFileSystemTypes_ParseLittleAndBigEndianFieldsWithBinaryPrimitives()
    {
        var pvd = new byte[2048];
        pvd[0] = 0x01;
        "CD001"u8.CopyTo(pvd.AsSpan(1, 5));
        pvd[6] = 0x01;
        Encoding.UTF8.GetBytes("SYSTEM".PadRight(32)).CopyTo(pvd.AsSpan(8, 32));
        Encoding.UTF8.GetBytes("VOLUME".PadRight(32)).CopyTo(pvd.AsSpan(40, 32));
        WriteBothEndianUInt32(pvd.AsSpan(80, 8), 12345u);
        WriteBothEndianUInt16(pvd.AsSpan(120, 4), 2);
        WriteBothEndianUInt16(pvd.AsSpan(124, 4), 1);
        WriteBothEndianUInt16(pvd.AsSpan(128, 4), 2048);
        WriteBothEndianUInt32(pvd.AsSpan(132, 8), 256u);
        BinaryPrimitives.WriteInt32LittleEndian(pvd.AsSpan(140, 4), 19);
        BinaryPrimitives.WriteInt32LittleEndian(pvd.AsSpan(144, 4), 20);
        BinaryPrimitives.WriteInt32BigEndian(pvd.AsSpan(148, 4), 21);
        BinaryPrimitives.WriteInt32BigEndian(pvd.AsSpan(152, 4), 22);
        WriteDirectoryRecord(pvd.AsSpan(156, 34), 18, 2048, isDirectory: true, [0x00]);

        var parsed = new PrimaryVolume(pvd);
        Assert.Equal("CD001", parsed.Identifier);
        Assert.Equal("SYSTEM", parsed.SystemIdentifier);
        Assert.Equal("VOLUME", parsed.VolumeIdentifier);
        Assert.Equal(12345, parsed.VolumeSpaceSize);
        Assert.Equal(2, parsed.VolumeSetSize);
        Assert.Equal(1, parsed.VolumeSequenceNumber);
        Assert.Equal(2048, parsed.LogicalBlockSize);
        Assert.Equal(256, parsed.PathTableSize);
        Assert.Equal(19, parsed.PathTableLocation);
        Assert.Equal(20, parsed.OptPathTableLocation);
        Assert.Equal(21, parsed.PathTableBELbaLocation);
        Assert.Equal(22, parsed.OptPathTableBELbaLocation);
        Assert.Equal(18u, parsed.RootDirectory.Location);
        Assert.Equal(2048, parsed.RootDirectory.DataLength);
    }

    [Fact]
    public void IsoImageFileSystemProvider_InvalidIso_DisposesStreamOnConstructorFailure()
    {
        var isoPath = Path.Combine(_tempDir, "invalid.iso");
        File.WriteAllBytes(isoPath, new byte[64]);

        Assert.ThrowsAny<Exception>(() => new IsoImageFileSystemProvider(isoPath));

        AssertFileReleasedAndDeletable(isoPath);
    }

    [Fact]
    public void IsoImageFileSystemProvider_ReadFileAndDoubleDispose_AreSafeAndReleaseHandle()
    {
        var expected = Encoding.UTF8.GetBytes("dispose test");
        var isoPath = WriteMinimalIso("double_dispose.ISO", "TEST.TXT", expected);

        var provider = new IsoImageFileSystemProvider(isoPath);
        Assert.Equal(expected, provider.ReadFile("TEST.TXT"));
        Assert.Null(provider.ReadFile("DOES_NOT_EXIST.TXT"));
        Assert.Equal(IsoDiscReader.SectorSize, provider.GetVolumeHeader().Length);

        provider.Dispose();
        var secondDisposeException = Record.Exception(provider.Dispose);

        Assert.Null(secondDisposeException);
        AssertFileReleasedAndDeletable(isoPath);
    }

    private string WriteNestedIso(string fileName, string dirName, string entryName, byte[] entryContent)
    {
        const int sectorSize = 2048;
        const uint totalSectors = 23;
        const uint rootDirSector = 18;
        const uint pathTableLSector = 19;
        const uint pathTableMSector = 20;
        const uint subDirSector = 21;
        const uint fileSector = 22;

        var image = new byte[totalSectors * sectorSize];

        var pvd = image.AsSpan(16 * sectorSize, sectorSize);
        pvd[0] = 0x01;
        "CD001"u8.CopyTo(pvd[1..6]);
        pvd[6] = 0x01;
        Encoding.ASCII.GetBytes("TESTVOL".PadRight(32)).CopyTo(pvd[40..72]);
        WriteBothEndianUInt32(pvd[80..88], totalSectors);
        WriteBothEndianUInt16(pvd[120..124], 1);
        WriteBothEndianUInt16(pvd[124..128], 1);
        WriteBothEndianUInt16(pvd[128..132], sectorSize);
        WriteBothEndianUInt32(pvd[132..140], 10);
        BinaryPrimitives.WriteUInt32LittleEndian(pvd[140..144], pathTableLSector);
        BinaryPrimitives.WriteUInt32BigEndian(pvd[148..152], pathTableMSector);
        WriteDirectoryRecord(pvd[156..190], rootDirSector, sectorSize, isDirectory: true, [0x00]);
        pvd[881] = 0x01;

        var term = image.AsSpan(17 * sectorSize, sectorSize);
        term[0] = 0xFF;
        "CD001"u8.CopyTo(term[1..6]);
        term[6] = 0x01;

        var root = image.AsSpan((int)rootDirSector * sectorSize, sectorSize);
        var offset = WriteDirectoryRecord(root, rootDirSector, sectorSize, isDirectory: true, [0x00]);
        offset += WriteDirectoryRecord(root[offset..], rootDirSector, sectorSize, isDirectory: true, [0x01]);
        WriteDirectoryRecord(root[offset..], subDirSector, sectorSize, isDirectory: true,
            Encoding.ASCII.GetBytes(dirName));

        var subDir = image.AsSpan((int)subDirSector * sectorSize, sectorSize);
        var subOffset = WriteDirectoryRecord(subDir, subDirSector, sectorSize, isDirectory: true, [0x00]);
        subOffset += WriteDirectoryRecord(subDir[subOffset..], rootDirSector, sectorSize, isDirectory: true, [0x01]);
        WriteDirectoryRecord(subDir[subOffset..], fileSector, (uint)entryContent.Length, isDirectory: false,
            Encoding.ASCII.GetBytes($"{entryName};1"));

        var pathL = image.AsSpan((int)pathTableLSector * sectorSize, sectorSize);
        pathL[0] = 1;
        BinaryPrimitives.WriteUInt32LittleEndian(pathL[2..6], rootDirSector);
        BinaryPrimitives.WriteUInt16LittleEndian(pathL[6..8], 1);

        var pathM = image.AsSpan((int)pathTableMSector * sectorSize, sectorSize);
        pathM[0] = 1;
        BinaryPrimitives.WriteUInt32BigEndian(pathM[2..6], rootDirSector);
        BinaryPrimitives.WriteUInt16BigEndian(pathM[6..8], 1);

        entryContent.CopyTo(image.AsSpan((int)fileSector * sectorSize, entryContent.Length));

        var isoPath = Path.Combine(_tempDir, fileName);
        File.WriteAllBytes(isoPath, image);
        return isoPath;
    }

    [Fact]
    public void DiskImage_CustomProbers_FirstMatchWinsAndSkipsRemainingProbers()
    {
        var reader = new FakeDiscReader();
        var calls = new List<string>();
        var firstFs = new StubDisposableFileSystem([1, 2, 3]);

        using (var disk = new DiskImage(reader,
               [
                   _ => { calls.Add("first"); return firstFs; },
                   _ => { calls.Add("second"); return new StubDisposableFileSystem([4, 5, 6]); }
               ]))
        {
            Assert.True(disk.HasFileSystem);
            Assert.Equal(["first"], calls);
            Assert.Equal([1, 2, 3], disk.ReadFile("ANY"));
        }

        Assert.Equal(1, firstFs.DisposeCount);
        Assert.Equal(1, reader.DisposeCount);
    }

    [Fact]
    public void DiskImage_CustomProbers_FallsBackToSecondProberAndThenToRaw()
    {
        var reader1 = new FakeDiscReader();
        var calls = new List<string>();
        var secondFs = new StubDisposableFileSystem([9, 8, 7]);

        using (var disk = new DiskImage(reader1,
               [
                   _ => { calls.Add("first"); return null; },
                   _ => { calls.Add("second"); return secondFs; }
               ]))
        {
            Assert.True(disk.HasFileSystem);
            Assert.Equal(["first", "second"], calls);
            Assert.Equal([9, 8, 7], disk.ReadFile("ANY"));
        }

        Assert.Equal(1, secondFs.DisposeCount);
        Assert.Equal(1, reader1.DisposeCount);

        var headerBytes = new byte[IsoDiscReader.SectorSize];
        headerBytes[0] = 0xAB;
        var reader2 = new FakeDiscReader(new() { [0] = headerBytes }, frameCount: 1);
        using (var rawDisk = new DiskImage(reader2, [_ => null, _ => null]))
        {
            Assert.False(rawDisk.HasFileSystem);
            Assert.Null(rawDisk.ReadFile("ANY"));
            Assert.Equal((byte)0xAB, rawDisk.GetVolumeHeader()[0]);
        }

        Assert.Equal(1, reader2.DisposeCount);
    }

    [Fact]
    public void DiskImage_CustomProberThrows_DisposesReader()
    {
        var reader = new FakeDiscReader();

        Assert.Throws<InvalidOperationException>(() =>
            new DiskImage(reader, [_ => throw new InvalidOperationException("prober failed")]));

        Assert.Equal(1, reader.DisposeCount);
    }

    [Fact]
    public void DiskImage_DisposableFileSystemThrowsOnDispose_StillDisposesReader()
    {
        var reader = new FakeDiscReader();
        var throwingFs = new StubDisposableFileSystem([1], throwOnDispose: true);
        var disk = new DiskImage(reader, [_ => throwingFs]);

        Assert.Throws<InvalidOperationException>(disk.Dispose);
        Assert.Equal(1, throwingFs.DisposeCount);
        Assert.Equal(1, reader.DisposeCount);

        // Second Dispose is a no-op
        Assert.Null(Record.Exception(disk.Dispose));
        Assert.Equal(1, throwingFs.DisposeCount);
        Assert.Equal(1, reader.DisposeCount);
    }

    [Fact]
    public void DiskImage_MultiSessionMultiTrack_ReadDataRawSelectsMatchingSessionAndTrackOffset()
    {
        var tracks = new[]
        {
            new DiscTrack { TrackNumber = 1, SessionNumber = 1, Mode = TrackMode.Mode1, FrameCount = 2, SectorSize = 2048, UserDataSize = 2048 },
            new DiscTrack { TrackNumber = 2, SessionNumber = 1, Mode = TrackMode.Mode1, FrameCount = 2, SectorSize = 2048, UserDataSize = 2048 },
            new DiscTrack { TrackNumber = 3, SessionNumber = 2, Mode = TrackMode.Mode1, FrameCount = 2, SectorSize = 2048, UserDataSize = 2048 }
        };

        var sectors = new Dictionary<(int TrackIndex, uint Lba), byte[]>
        {
            [(0, 0)] = [0x10],
            [(1, 1)] = [0x21],
            [(2, 0)] = [0x30]
        };

        var reader = new MultiTrackFakeDiscReader(tracks, sectors);
        using var disk = new DiskImage(reader, []);

        var buf = new byte[1];
        Assert.True(disk.ReadDataRaw(buf, sector: 0, track: 0, session: 1));
        Assert.Equal((byte)0x10, buf[0]);

        Assert.True(disk.ReadDataRaw(buf, sector: 1, track: 1, session: 1));
        Assert.Equal((byte)0x21, buf[0]);

        Assert.True(disk.ReadDataRaw(buf, sector: 0, track: 0, session: 2));
        Assert.Equal((byte)0x30, buf[0]);

        Assert.False(disk.ReadDataRaw(buf, sector: 0, track: 2, session: 1));
        Assert.False(disk.ReadDataRaw(buf, sector: 0, track: 1, session: 2));
        Assert.False(disk.ReadDataRaw(buf, sector: 0, track: 0, session: 3));
    }

    private sealed class StubDisposableFileSystem(byte[] payload, bool throwOnDispose = false) : IFileSystem, IDisposable
    {
        public int DisposeCount { get; private set; }

        public byte[]? ReadFile(string fileName) => payload;

        public byte[] GetVolumeHeader() => payload;

        public void Dispose()
        {
            DisposeCount++;
            if (throwOnDispose)
                throw new InvalidOperationException("fs dispose failed");
        }
    }

    private sealed class MultiTrackFakeDiscReader(
        DiscTrack[] tracks,
        Dictionary<(int TrackIndex, uint Lba), byte[]> sectors) : IDiscReader
    {
        public IReadOnlyList<DiscTrack> Tracks => tracks;

        public bool ReadSector(int trackIndex, uint relativeLba, Span<byte> buffer) =>
            ReadData(trackIndex, relativeLba, buffer);

        public bool ReadData(int trackIndex, uint relativeLba, Span<byte> buffer)
        {
            if (!sectors.TryGetValue((trackIndex, relativeLba), out var data) || buffer.Length > data.Length)
                return false;

            data.AsSpan(0, buffer.Length).CopyTo(buffer);
            return true;
        }

        public List<string> GetAllTrackFiles() => ["multisession.disc"];

        public void Dispose()
        {
        }
    }

    private sealed class TrackingDiscReaderFactory(IDiscReader reader) : IDiscReaderFactory
    {
        public int CreateCalls { get; private set; }
        public string? LastFilePath { get; private set; }
        public DiscReadMode? LastReadMode { get; private set; }

        public IDiscReader Create(string filePath, DiscReadMode readMode)
        {
            CreateCalls++;
            LastFilePath = filePath;
            LastReadMode = readMode;
            return reader;
        }
    }

    private sealed class FakeDiscReader(Dictionary<uint, byte[]>? sectors = null, uint frameCount = 0) : IDiscReader
    {
        private readonly Dictionary<uint, byte[]> _sectors = sectors ?? [];

        private readonly DiscTrack[] _tracks =
        [
            new DiscTrack
            {
                TrackNumber = 1,
                SessionNumber = 1,
                Mode = TrackMode.Mode1,
                StartLba = 0,
                FrameCount = frameCount,
                ByteLength = (long)frameCount * 2048,
                SectorSize = 2048,
                SectorHeaderSize = 0,
                UserDataSize = 2048
            }
        ];

        public int DisposeCount { get; private set; }

        public IReadOnlyList<DiscTrack> Tracks => _tracks;

        public bool ReadSector(int trackIndex, uint relativeLba, Span<byte> buffer)
        {
            return trackIndex == 0 && buffer.Length <= 2048 && ReadData(trackIndex, relativeLba, buffer);
        }

        public bool ReadData(int trackIndex, uint relativeLba, Span<byte> buffer)
        {
            if (trackIndex != 0 || !_sectors.TryGetValue(relativeLba, out var data))
                return false;

            if (buffer.Length > data.Length)
                return false;

            data.AsSpan(0, buffer.Length).CopyTo(buffer);
            return true;
        }

        public List<string> GetAllTrackFiles() => ["fake.disc"];

        public void Dispose()
        {
            DisposeCount++;
        }
    }
}