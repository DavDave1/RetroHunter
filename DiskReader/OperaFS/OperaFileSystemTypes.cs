using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace DiskReader.OperaFS;

public class VolumeHeaderInfo
{
    public const int HeaderSize = 132;

    private static readonly byte[] VOLUME_HEADER_IDENTIFIER = [0x01, 0x5A, 0x5A, 0x5A, 0x5A, 0x5A, 0x01];

    public VolumeHeaderInfo(ReadOnlySpan<byte> data)
    {
        if (data.Length != HeaderSize)
            throw new ArgumentException("Invalid volume header size", nameof(data));

        if (!HasValidIdentifier(data))
            throw new UnsupportedFormatException("Invalid volume header identifier");

        Comment = Encoding.UTF8.GetString(data[8..40]).Replace("\0", "");
        Label = Encoding.UTF8.GetString(data[40..72]).Replace("\0", "");
        BlockSize = BinaryPrimitives.ReadUInt32BigEndian(data[76..80]);
        BlockCount = BinaryPrimitives.ReadUInt32BigEndian(data[80..84]);
        RootDirectoryIdentifier = BinaryPrimitives.ReadUInt32BigEndian(data[84..88]);
        RootDirectoryBlocksCount = BinaryPrimitives.ReadUInt32BigEndian(data[88..92]);
        RootDirectoryBlockSize = BinaryPrimitives.ReadUInt32BigEndian(data[92..96]);
        RootDirectoryCopiesCount = BinaryPrimitives.ReadUInt32BigEndian(data[96..100]);
        RootDirectoryFirstCopyLocation = BinaryPrimitives.ReadUInt32BigEndian(data[100..104]);
    }

    public static bool HasValidIdentifier(ReadOnlySpan<byte> data)
    {
        return data.Length >= VOLUME_HEADER_IDENTIFIER.Length &&
               data[..VOLUME_HEADER_IDENTIFIER.Length].SequenceEqual(VOLUME_HEADER_IDENTIFIER);
    }

    public static bool TryParse(ReadOnlySpan<byte> data, [NotNullWhen(true)] out VolumeHeaderInfo? volumeHeader)
    {
        if (data.Length != HeaderSize || !HasValidIdentifier(data))
        {
            volumeHeader = null;
            return false;
        }

        volumeHeader = new VolumeHeaderInfo(data);
        return true;
    }

    public string Comment { get; }

    public string Label { get; }

    public uint BlockSize { get; }

    public uint BlockCount { get; }

    public uint RootDirectoryIdentifier { get; }

    public uint RootDirectoryBlocksCount { get; }

    public uint RootDirectoryBlockSize { get; }

    public uint RootDirectoryCopiesCount { get; }

    public uint RootDirectoryFirstCopyLocation { get; }
}

public class OperaFsDirectory
{
    public OperaFsDirectory(OperaFsDirectoryHeader header, IEnumerable<OperaFsEntry>? entries = null)
    {
        ArgumentNullException.ThrowIfNull(header);

        Header = header;
        if (entries != null)
            Entries.AddRange(entries);
    }

    public OperaFsDirectoryHeader Header { get; }

    public List<OperaFsEntry> Entries { get; } = [];
}

public class OperaFsDirectoryHeader
{
    public const int HeaderSize = 20;

    public OperaFsDirectoryHeader(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize)
            throw new ArgumentException("Invalid OperaFS directory header size", nameof(data));

        NextBlock = BinaryPrimitives.ReadInt32BigEndian(data[..4]);
        PreviousBlock = BinaryPrimitives.ReadInt32BigEndian(data[4..8]);
        Flags = BinaryPrimitives.ReadUInt32BigEndian(data[8..12]);
        DirectoryEndOffset = BinaryPrimitives.ReadUInt32BigEndian(data[12..16]);
        DirectoryStartOffset = BinaryPrimitives.ReadUInt32BigEndian(data[16..20]);
    }

    public int NextBlock { get; }

    public int PreviousBlock { get; }

    public uint Flags { get; }

    public uint DirectoryEndOffset { get; }

    public uint DirectoryStartOffset { get; }
}

public class OperaFsEntry
{
    public const int EntrySize = 72;

    public OperaFsEntry(ReadOnlySpan<byte> data)
    {
        if (data.Length < EntrySize)
            throw new ArgumentException("Invalid OperaFS directory entry size", nameof(data));

        Flags = BinaryPrimitives.ReadUInt32BigEndian(data[..4]);
        Identifier = BinaryPrimitives.ReadUInt32BigEndian(data[4..8]);
        EntryType = Encoding.ASCII.GetString(data[8..12]);
        BlockSize = BinaryPrimitives.ReadUInt32BigEndian(data[12..16]);
        ByteCount = BinaryPrimitives.ReadUInt32BigEndian(data[16..20]);
        BlockCount = BinaryPrimitives.ReadUInt32BigEndian(data[20..24]);
        Burst = BinaryPrimitives.ReadUInt32BigEndian(data[24..28]);
        Gap = BinaryPrimitives.ReadUInt32BigEndian(data[28..32]);
        FileName = Encoding.ASCII.GetString(data[32..64]).Replace("\0", "");
        CopiesCount = BinaryPrimitives.ReadUInt32BigEndian(data[64..68]);
        Offset = BinaryPrimitives.ReadUInt32BigEndian(data[68..72]);
    }

    public uint Flags { get; }

    public uint Identifier { get; }

    public string EntryType { get; }

    public uint BlockSize { get; }

    public uint ByteCount { get; }

    public uint BlockCount { get; }

    public uint Burst { get; }

    public uint Gap { get; }

    public string FileName { get; }

    public uint CopiesCount { get; }

    public uint Offset { get; }

    public bool IsFile()
    {
        return (Flags & 0x2) == 0x2;
    }

    public bool IsDir()
    {
        return (Flags & 0x7) == 0x7;
    }

    public bool IsLastEntry()
    {
        return (Flags & 0x40000000) != 0;
    }

    public bool IsLastEntryInBlock()
    {
        return (Flags & 0x80000000) != 0;
    }
}