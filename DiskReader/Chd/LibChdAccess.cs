using System.Runtime.InteropServices;
using System.Text;
using DiskReader.BinCue;
using static DiskReader.BinCue.Track;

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

        return GetMetadataInternal(chd_file, ChdConstants.DVD_METADATA_TAG, 0, metadataStr, (uint)metadataStr.Length,
            ref resultLen, IntPtr.Zero, IntPtr.Zero) == 0;
    }

    internal static Track? GetMetadata(SafeChdHandle chd_file, uint tack_index)
    {
        var metadataStr = new byte[256];
        uint resultLen = 0;

        var result = GetMetadataInternal(chd_file, ChdConstants.CDROM_TRACK_METADATA2_TAG, tack_index, metadataStr,
            (uint)metadataStr.Length, ref resultLen, IntPtr.Zero, IntPtr.Zero);

        // Failed, try with V1 metadata
        if (result != 0)
            result = GetMetadataInternal(chd_file, ChdConstants.CDROM_TRACK_METADATA_TAG, tack_index, metadataStr,
                (uint)metadataStr.Length, ref resultLen, IntPtr.Zero, IntPtr.Zero);

        // Failed, is this a GDROM
        if (result != 0)
            result = GetMetadataInternal(chd_file, ChdConstants.GDROM_TRACK_METADATA_TAG, tack_index, metadataStr,
                (uint)metadataStr.Length, ref resultLen, IntPtr.Zero, IntPtr.Zero);

        // Failed, is this a DVD
        if (result != 0)
        {
            result = GetMetadataInternal(chd_file, ChdConstants.DVD_METADATA_TAG, tack_index, metadataStr,
                (uint)metadataStr.Length, ref resultLen, IntPtr.Zero, IntPtr.Zero);
            if (result == 0)
            {
                var header = GetHeader(chd_file);
                return CreateDvdTrack(header.hunkbytes, header.totalhunks);
            }
        }

        if (result != 0) return null;

        var metadata = Encoding.UTF8.GetString(metadataStr[..(int)resultLen]).Split(' ').ToList();

        return new Track
        {
            TrackNr = int.Parse(metadata[0].Replace("TRACK:", "")),
            TrackType = TypeStringToTrackMode(metadata[1].Replace("TYPE:", "")),
            TrackSize = int.Parse(metadata[3].Replace("FRAMES:", "")),
            SectorSize = ChdConstants.CHD_CD_SECTOR_DATA_SIZE,
            SessionNr = 1
        };
    }


    internal static Track CreateDvdTrack(uint hunkBytes, uint totalHunks)
    {
        return new Track
        {
            TrackNr = 0,
            TrackType = ETrackType.Mode1,
            TrackSize = (long)hunkBytes * totalHunks,
            SectorSize = (int)hunkBytes,
            SessionNr = 1
        };
    }

    private static ETrackType TypeStringToTrackMode(string type)
    {
        return type switch
        {
            "MODE1_RAW" => ETrackType.Mode1Raw,
            "MODE1" => ETrackType.Mode1,
            "MODE2" => ETrackType.Mode2,
            "MODE2_RAW" => ETrackType.Mode2Raw,
            "MODE2_FORM1" => ETrackType.Mode2Form1,
            "MODE2_FORM2" => ETrackType.Mode2Form2,
            "MODE2_FORM_MIX" => ETrackType.Mode2FormMix,
            "AUDIO" => ETrackType.Audio,
            _ => throw new UnsupportedFormatException($"Unknown track type '{type}'.")
        };
    }

    [LibraryImport("chdr", EntryPoint = "chd_get_metadata")]
    private static partial int GetMetadataInternal(SafeChdHandle chd_file, uint searchtag, uint searchindex,
        byte[] output, uint outputLen, ref uint resultLen, IntPtr resultTag, IntPtr resultflags);

    [LibraryImport("chdr", EntryPoint = "chd_get_header")]
    private static partial nint GetHeaderPtr(SafeChdHandle chd_file);

    private static unsafe ChdHeader GetHeader(SafeChdHandle chd_file)
    {
        var headerPtr = GetHeaderPtr(chd_file);
        if (headerPtr == 0)
            throw new InvalidOperationException("chd_get_header returned a null pointer.");

        return *(ChdHeader*)headerPtr;
    }
}