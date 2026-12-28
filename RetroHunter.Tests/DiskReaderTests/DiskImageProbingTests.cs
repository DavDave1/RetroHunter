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
            Assert.Equal([isoPath], disk.GetAllTrackFiles());
            Assert.Equal(expected, disk.ReadFile("HELLO.TXT"));
            Assert.Null(disk.ReadFile("MISSING.TXT"));
        }

        AssertFileReleasedAndDeletable(isoPath);
    }

    [Fact]
    public void RawIsoFileSystemProvider_FailedProbe_DisposesReaderAndReleasesHandle()
    {
        var (cuePath, binPath) = WriteFakeCueBin("rawiso_fail");

        Assert.Throws<UnsupportedFormatException>(() =>
            new RawIsoFileSystemProvider(cuePath, DiskImage.ReadMode.SkipAudioTracks));

        AssertFileReleasedAndDeletable(binPath);
    }

    [Fact]
    public void OperaFileSystemProvider_FailedProbe_DisposesReaderAndReleasesHandle()
    {
        var (cuePath, binPath) = WriteFakeCueBin("opera_fail");

        Assert.Throws<UnsupportedFormatException>(() =>
            new OperaFileSystemProvider(cuePath, DiskImage.ReadMode.SkipAudioTracks));

        AssertFileReleasedAndDeletable(binPath);
    }

    [Fact]
    public void DiskImage_ProbingCueBinToRawProvider_DoesNotLeakHandles()
    {
        var (cuePath, binPath) = WriteFakeCueBin("probe_raw");

        using (var disk = new DiskImage(cuePath))
        {
            if (OperatingSystem.IsLinux())
                Assert.Equal(1, CountOpenFileHandles(binPath));

            Assert.Equal([cuePath, binPath], disk.GetAllTrackFiles());
        }

        AssertFileReleasedAndDeletable(binPath);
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

        provider.Dispose();
        var secondDisposeException = Record.Exception(provider.Dispose);

        Assert.Null(secondDisposeException);
        AssertFileReleasedAndDeletable(isoPath);
    }
}