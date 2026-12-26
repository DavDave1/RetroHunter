using System.Reflection;
using System.Runtime.InteropServices;
using DiskReader.Chd;

namespace RetroHunter.Tests.DiskReaderTests;

public class ChdHeaderLayoutTests
{
    private static readonly Type ChdConstantsType =
        typeof(ChdDataReader).Assembly.GetType("DiskReader.Chd.ChdConstants", throwOnError: true)!;

    private static readonly Type ChdHeaderType =
        typeof(ChdDataReader).Assembly.GetType("DiskReader.Chd.ChdHeader", throwOnError: true)!;

    private static readonly Type SafeChdHandleType =
        typeof(ChdDataReader).Assembly.GetType("DiskReader.Chd.SafeChdHandle", throwOnError: true)!;

    [Fact]
    public void ChdConstants_ChecksumLengths_MatchLibChdr()
    {
        var md5Bytes = (int)ChdConstantsType.GetField("CHD_MD5_BYTES", BindingFlags.Public | BindingFlags.Static)!
            .GetRawConstantValue()!;
        var sha1Bytes = (int)ChdConstantsType.GetField("CHD_SHA1_BYTES", BindingFlags.Public | BindingFlags.Static)!
            .GetRawConstantValue()!;

        Assert.Equal(16, md5Bytes);
        Assert.Equal(20, sha1Bytes);
    }

    [Fact]
    public void ChdHeader_HasSequentialLayout()
    {
        var layout = ChdHeaderType.StructLayoutAttribute;
        Assert.NotNull(layout);
        Assert.Equal(LayoutKind.Sequential, layout.Value);
    }

    [Theory]
    [InlineData("length", 0)]
    [InlineData("version", 4)]
    [InlineData("flags", 8)]
    [InlineData("compression", 12)]
    [InlineData("hunkbytes", 28)]
    [InlineData("totalhunks", 32)]
    [InlineData("logicalbytes", 40)]
    [InlineData("metaoffset", 48)]
    [InlineData("mapoffset", 56)]
    [InlineData("md5", 64)]
    [InlineData("parentmd5", 80)]
    [InlineData("sha1", 96)]
    [InlineData("rawsha1", 116)]
    [InlineData("parentsha1", 136)]
    [InlineData("unitbytes", 156)]
    [InlineData("unitcount", 160)]
    [InlineData("hunkcount", 168)]
    [InlineData("mapentrybytes", 172)]
    [InlineData("rawmap", 176)]
    public void ChdHeader_FieldOffsets_MatchLibChdr(string fieldName, int expectedOffset)
    {
        var actualOffset = Marshal.OffsetOf(ChdHeaderType, fieldName).ToInt32();
        Assert.Equal(expectedOffset, actualOffset);
    }

    [Fact]
    public void ChdHeader_TrailingFieldsAndSize_MatchLibChdr()
    {
        var afterRawMap = 176 + IntPtr.Size;

        Assert.Equal(afterRawMap, Marshal.OffsetOf(ChdHeaderType, "obsolete_cylinders").ToInt32());
        Assert.Equal(afterRawMap + 4, Marshal.OffsetOf(ChdHeaderType, "obsolete_sectors").ToInt32());
        Assert.Equal(afterRawMap + 8, Marshal.OffsetOf(ChdHeaderType, "obsolete_heads").ToInt32());
        Assert.Equal(afterRawMap + 12, Marshal.OffsetOf(ChdHeaderType, "obsolete_hunksize").ToInt32());

        var expectedSize = IntPtr.Size == 8 ? 200 : 196;
        Assert.Equal(expectedSize, Marshal.SizeOf(ChdHeaderType));
    }

    [Fact]
    public void SafeChdHandle_InheritsFromSafeHandle()
    {
        Assert.True(typeof(SafeHandle).IsAssignableFrom(SafeChdHandleType));
    }

    [Fact]
    public void SafeChdHandle_DefaultHandle_IsInvalidAndDisposesCleanly()
    {
        using var handle = (SafeHandle)Activator.CreateInstance(SafeChdHandleType, nonPublic: false)!;

        Assert.True(handle.IsInvalid);
        Assert.False(handle.IsClosed);

        handle.Dispose();

        Assert.True(handle.IsInvalid);
        Assert.True(handle.IsClosed);

        // Dispose must be idempotent.
        var exception = Record.Exception(() => handle.Dispose());
        Assert.Null(exception);
    }

    [Fact]
    public void SafeChdHandle_NonOwningHandle_IsValidAndDisposesWithoutClosingNativeHandle()
    {
        var ctor = SafeChdHandleType.GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            [typeof(IntPtr), typeof(bool)],
            modifiers: null);
        Assert.NotNull(ctor);

        using var handle = (SafeHandle)ctor.Invoke([new IntPtr(0x1234), false]);

        Assert.False(handle.IsInvalid);
        Assert.False(handle.IsClosed);

        var exception = Record.Exception(() => handle.Dispose());
        Assert.Null(exception);
        Assert.True(handle.IsClosed);
    }
}
