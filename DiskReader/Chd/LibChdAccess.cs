using System.Runtime.InteropServices;
using System.Text;

namespace DiskReader.Chd;

internal static partial class LibChdAccess
{
    [LibraryImport("chdr", EntryPoint = "chd_open", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int Open(string filename, int mode, IntPtr parent, out SafeChdHandle chd_file);

    [LibraryImport("chdr", EntryPoint = "chd_close")]
    internal static partial void Close(IntPtr chd_file);

    [LibraryImport("chdr", EntryPoint = "chd_read")]
    internal static partial int ReadHunk(SafeChdHandle chd_file, uint hunknum, byte[] buffer);

    internal static uint GetHunkSize(SafeChdHandle chd_file)
    {
        var header = GetHeader(chd_file);
        return header.hunkbytes;
    }

    internal static bool IsDvd(SafeChdHandle chd_file)
    {
        var metadataStr = new byte[256];
        uint resultLen = 0;

        return GetMetadata(chd_file, ChdConstants.DVD_METADATA_TAG, 0, metadataStr, (uint)metadataStr.Length,
            ref resultLen) == 0;
    }

    internal static int GetMetadata(SafeChdHandle chd_file, uint searchtag, uint searchindex,
        byte[] output, uint outputLen, ref uint resultLen)
    {
        return GetMetadataInternal(chd_file, searchtag, searchindex, output, outputLen, ref resultLen,
            IntPtr.Zero, IntPtr.Zero);
    }

    internal static DiscTrack? GetMetadata(SafeChdHandle chd_file, uint trackIndex, uint startLba = 0)
    {
        var metadataStr = new byte[256];
        uint resultLen = 0;

        var result = GetMetadataInternal(chd_file, ChdConstants.CDROM_TRACK_METADATA2_TAG, trackIndex, metadataStr,
            (uint)metadataStr.Length, ref resultLen, IntPtr.Zero, IntPtr.Zero);

        // Failed, try with V1 metadata
        if (result != 0)
            result = GetMetadataInternal(chd_file, ChdConstants.CDROM_TRACK_METADATA_TAG, trackIndex, metadataStr,
                (uint)metadataStr.Length, ref resultLen, IntPtr.Zero, IntPtr.Zero);

        // Failed, is this a GDROM
        if (result != 0)
            result = GetMetadataInternal(chd_file, ChdConstants.GDROM_TRACK_METADATA_TAG, trackIndex, metadataStr,
                (uint)metadataStr.Length, ref resultLen, IntPtr.Zero, IntPtr.Zero);

        // Failed, is this a DVD
        if (result != 0)
        {
            result = GetMetadataInternal(chd_file, ChdConstants.DVD_METADATA_TAG, trackIndex, metadataStr,
                (uint)metadataStr.Length, ref resultLen, IntPtr.Zero, IntPtr.Zero);
            if (result == 0)
            {
                var header = GetHeader(chd_file);
                return ChdMetadataParser.CreateDvdTrack(header.hunkbytes, header.totalhunks);
            }
        }

        if (result != 0) return null;

        var metadata = Encoding.UTF8.GetString(metadataStr[..(int)resultLen]);
        return ChdMetadataParser.ParseTrackMetadata(metadata, startLba);
    }

    internal static DiscTrack CreateDvdTrack(uint hunkBytes, uint totalHunks)
    {
        return ChdMetadataParser.CreateDvdTrack(hunkBytes, totalHunks);
    }

    [LibraryImport("chdr", EntryPoint = "chd_get_metadata")]
    private static partial int GetMetadataInternal(SafeChdHandle chd_file, uint searchtag, uint searchindex,
        byte[] output, uint outputLen, ref uint resultLen, IntPtr resultTag, IntPtr resultflags);

    [LibraryImport("chdr", EntryPoint = "chd_get_header")]
    private static partial nint GetHeaderPtr(SafeChdHandle chd_file);

    internal static unsafe ChdHeader GetHeader(SafeChdHandle chd_file)
    {
        var headerPtr = GetHeaderPtr(chd_file);
        if (headerPtr == 0)
            throw new InvalidOperationException("chd_get_header returned a null pointer.");

        return *(ChdHeader*)headerPtr;
    }
}