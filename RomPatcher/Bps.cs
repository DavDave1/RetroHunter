using System.Buffers;
using System.Buffers.Binary;
using System.IO.Hashing;
using System.Text;

namespace RomPatcher;

/// <summary>
///     https://github.com/blakesmith/rombp/blob/master/docs/bps_spec.md
/// </summary>
public class Bps : IDisposable
{
    private const int ChecksumBufferSize = 81920;

    private readonly Stream _bps;

    private readonly string _patchFile;

    private long _actionsStartPosition;

    private string _metadata = "";

    private uint _patchChecksum;

    private ulong _sourceSize;

    private Bps(string patchFile)
    {
        _bps = File.OpenRead(patchFile);
        _patchFile = patchFile;
    }

    public uint SourceChecksum { get; private set; }

    public uint TargetChecksum { get; private set; }

    public ulong TargetLength { get; private set; }

    public void Dispose()
    {
        _bps.Dispose();
    }

    public static async Task<Bps> Create(string patchFile)
    {
        var bps = new Bps(patchFile);

        await bps.ParseHeader();

        return bps;
    }

    public bool IsValid()
    {
        return ComputeChecksum() == _patchChecksum;
    }

    public void BeginRead()
    {
        SeekBegin();
    }

    public async Task<IAction> Next()
    {
        var data = DecodeNumber();
        var commandId = data & 3;
        var length = (data >> 2) + 1;

        return commandId switch
        {
            0 => new SourceReadAction(length),
            1 => new TargetReadAction(await ReadData(length)),
            2 => new SourceCopyAction(length, DecodeOffset()),
            3 => new TargetCopyAction(length, DecodeOffset()),
            _ => throw new ArgumentException("Invalid command id", _patchFile)
        };
    }

    public bool HasNext()
    {
        return _bps.Position < _bps.Length - 12;
    }

    public void Reset()
    {
        _bps.Seek(_actionsStartPosition, SeekOrigin.Begin);
    }

    private async Task ParseHeader()
    {
        var buffer = new byte[4];

        await _bps.ReadExactlyAsync(buffer);

        var bpsId = Encoding.ASCII.GetString(buffer);

        if (bpsId != "BPS1")
            throw new ArgumentException("Not a valid BPS file", _patchFile);

        _sourceSize = DecodeNumber();
        TargetLength = DecodeNumber();

        var metadataSize = DecodeNumber();

        var metadataBuffer = new byte[metadataSize];

        await _bps.ReadExactlyAsync(metadataBuffer);

        _actionsStartPosition = _bps.Position;

        _metadata = Encoding.UTF8.GetString(metadataBuffer);

        if (_bps.Length < 12 || _actionsStartPosition > _bps.Length - 12)
            throw new EndOfStreamException($"BPS file '{_patchFile}' is truncated.");

        _bps.Seek(-12, SeekOrigin.End);

        var u32Buffer = new byte[4];

        await _bps.ReadExactlyAsync(u32Buffer);
        SourceChecksum = BinaryPrimitives.ReadUInt32LittleEndian(u32Buffer);

        await _bps.ReadExactlyAsync(u32Buffer);
        TargetChecksum = BinaryPrimitives.ReadUInt32LittleEndian(u32Buffer);

        await _bps.ReadExactlyAsync(u32Buffer);
        _patchChecksum = BinaryPrimitives.ReadUInt32LittleEndian(u32Buffer);

        SeekBegin();
    }

    private uint ComputeChecksum()
    {
        var remaining = _bps.Length - 4;
        if (remaining < 0)
            throw new EndOfStreamException($"BPS file '{_patchFile}' is truncated.");

        _bps.Seek(0, SeekOrigin.Begin);

        var crc32 = new Crc32();
        var buffer = ArrayPool<byte>.Shared.Rent(ChecksumBufferSize);
        try
        {
            while (remaining > 0)
            {
                var toRead = (int)Math.Min(ChecksumBufferSize, remaining);
                var read = _bps.Read(buffer, 0, toRead);
                if (read == 0)
                    throw new EndOfStreamException(
                        $"Unexpected end of BPS stream while computing checksum for '{_patchFile}'.");

                crc32.Append(buffer.AsSpan(0, read));
                remaining -= read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
            SeekBegin();
        }

        return crc32.GetCurrentHashAsUInt32();
    }

    private ulong DecodeNumber()
    {
        ulong data = 0, shift = 1;
        while (true)
        {
            var x = ReadByte();
            data += (x & 0x7f) * shift;
            if ((x & 0x80) != 0)
                break;

            shift <<= 7;
            data += shift;
        }

        return data;
    }

    private long DecodeOffset()
    {
        var data = DecodeNumber();

        var offset = (long)(data >> 1);

        if ((data & 1) != 0)
            offset = -offset;

        return offset;
    }

    private ulong ReadByte()
    {
        var b = _bps.ReadByte();
        if (b < 0)
            throw new EndOfStreamException($"Unexpected end of BPS stream while reading '{_patchFile}'.");

        return (ulong)b;
    }

    private async Task<byte[]> ReadData(ulong length)
    {
        var buffer = new byte[length];
        await _bps.ReadExactlyAsync(buffer);
        return buffer;
    }

    private void SeekBegin()
    {
        _bps.Seek(_actionsStartPosition, SeekOrigin.Begin);
    }
}

public interface IAction
{
    Task Apply(BpsStream src, BpsStream tgt);
}

public class BpsStream(Stream stream)
{
    public long RelativeOffset;
    public readonly Stream Stream = stream;
}

public class SourceReadAction(ulong length) : IAction
{
    public async Task Apply(BpsStream src, BpsStream tgt)
    {
        var srcPos = src.Stream.Position;
        src.Stream.Seek(tgt.Stream.Position, SeekOrigin.Begin);

        var data = new byte[length];
        await src.Stream.ReadExactlyAsync(data);

        await tgt.Stream.WriteAsync(data);

        src.Stream.Seek(srcPos, SeekOrigin.Begin);
    }
}

public class TargetReadAction(byte[] data) : IAction
{
    public async Task Apply(BpsStream src, BpsStream tgt)
    {
        await tgt.Stream.WriteAsync(data);
    }
}

public class SourceCopyAction(ulong length, long sourceOffset) : IAction
{
    public async Task Apply(BpsStream src, BpsStream tgt)
    {
        src.RelativeOffset += sourceOffset;
        src.Stream.Seek(src.RelativeOffset, SeekOrigin.Begin);

        var data = new byte[length];
        await src.Stream.ReadExactlyAsync(data);

        await tgt.Stream.WriteAsync(data);

        src.RelativeOffset += (long)length;
    }
}

public class TargetCopyAction(ulong length, long targetOffset) : IAction
{
    private const int RepeatBufferSize = 8192;

    public async Task Apply(BpsStream src, BpsStream tgt)
    {
        tgt.RelativeOffset += targetOffset;

        var remaining = (long)length;
        while (remaining > 0)
        {
            var tgtPosition = tgt.Stream.Position;
            tgt.Stream.Seek(tgt.RelativeOffset, SeekOrigin.Begin);

            var readLength = Math.Min(tgt.Stream.Length - tgt.Stream.Position, remaining);
            var data = new byte[readLength];
            await tgt.Stream.ReadExactlyAsync(data);

            tgt.Stream.Seek(tgtPosition, SeekOrigin.Begin);

            // Special handling of case in which patch is reading the last byte of target and writing it
            // to target itself. This means that patch actually wants to append the same byte remaining times
            // to the target. Append repeated bytes all at once to speed up patching.
            if (readLength == 1)
            {
                await AppendLastByte(data[0], remaining, tgt.Stream);
                tgt.RelativeOffset += remaining;
                break;
            }

            await tgt.Stream.WriteAsync(data);
            tgt.RelativeOffset += readLength;

            remaining -= readLength;
        }
    }

    private static async Task AppendLastByte(byte data, long count, Stream tgt)
    {
        var bufferSize = (int)Math.Min(RepeatBufferSize, count);
        var buffer = ArrayPool<byte>.Shared.Rent(bufferSize);
        try
        {
            buffer.AsSpan(0, bufferSize).Fill(data);
            var remaining = count;
            while (remaining > 0)
            {
                var toWrite = (int)Math.Min(bufferSize, remaining);
                await tgt.WriteAsync(buffer.AsMemory(0, toWrite));
                remaining -= toWrite;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}