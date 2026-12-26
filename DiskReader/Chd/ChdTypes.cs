using System.Runtime.InteropServices;

namespace DiskReader.Chd;

internal static class ChdConstants
{
    public const int CHD_MD5_BYTES = 16;
    public const int CHD_SHA1_BYTES = 20;

    public const int CHD_OPEN_READ = 1;
    public const int CHD_OPEN_READ_WRITE = 2;

    public const int CHD_CD_SECTOR_DATA_SIZE = 2352 + 96;


    public static uint CDROM_TRACK_METADATA_TAG = MakeTag('C', 'H', 'T', 'R');
    public static uint CDROM_TRACK_METADATA2_TAG = MakeTag('C', 'H', 'T', '2');
    public static uint GDROM_TRACK_METADATA_TAG = MakeTag('C', 'H', 'G', 'D');
    public static uint HARD_DISK_METADATA_TAG = MakeTag('G', 'D', 'D', 'D');
    public static uint DVD_METADATA_TAG = MakeTag('D', 'V', 'D', ' ');

    private static uint MakeTag(char c1, char c2, char c3, char c4)
    {
        return (uint)((c1 << 24) | (c2 << 16) | (c3 << 8) | c4);
    }
}

// Fields are populated by native libchdr (chd_get_header).
#pragma warning disable CS0649
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ChdHeader
{
    public uint length; /* length of header data */
    public uint version; /* drive format version */
    public uint flags; /* flags field */

    public fixed uint compression[4]; /* compression type */
    public uint hunkbytes; /* number of bytes per hunk */
    public uint totalhunks; /* total # of hunks represented */
    public ulong logicalbytes; /* logical size of the data */
    public ulong metaoffset; /* offset in file of first metadata */
    public ulong mapoffset; /* TOOD V5 */
    public fixed byte md5[ChdConstants.CHD_MD5_BYTES]; /* overall MD5 checksum */
    public fixed byte parentmd5[ChdConstants.CHD_MD5_BYTES]; /* overall MD5 checksum of parent */
    public fixed byte sha1[ChdConstants.CHD_SHA1_BYTES]; /* overall SHA1 checksum */
    public fixed byte rawsha1[ChdConstants.CHD_SHA1_BYTES]; /* SHA1 checksum of raw data */
    public fixed byte parentsha1[ChdConstants.CHD_SHA1_BYTES]; /* overall SHA1 checksum of parent */
    public uint unitbytes; /* TODO V5 */
    public ulong unitcount; /* TODO V5 */
    public uint hunkcount; /* TODO V5 */

    /* map information */
    public uint mapentrybytes; /* length of each entry in a map (V5) */
    public UIntPtr rawmap; /* raw map data */

    public uint obsolete_cylinders; /* obsolete field -- do not use! */
    public uint obsolete_sectors; /* obsolete field -- do not use! */
    public uint obsolete_heads; /* obsolete field -- do not use! */
    public uint obsolete_hunksize; /* obsolete field -- do not use! */
}
#pragma warning restore CS0649
