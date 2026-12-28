using System.IO.Hashing;

namespace RomPatcher;

public class Patcher
{
    private readonly bool _leaveOpen;
    private readonly string? _patchFile;
    private readonly Stream? _patchStream;
    private readonly Stream _source;
    private readonly string? _targetRom;
    private readonly Stream? _targetStream;

    public Patcher(string patchFile, Stream source, string targetRom)
    {
        ArgumentNullException.ThrowIfNull(patchFile);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(targetRom);

        _patchFile = patchFile;
        _source = source;
        _targetRom = targetRom;
    }

    /// <summary>
    ///     Creates a patcher that operates directly on streams.
    ///     <paramref name="leaveOpen"/> controls whether <paramref name="patchStream"/> is left open after
    ///     <see cref="ApplyPatch"/> completes; <paramref name="source"/> and <paramref name="target"/> remain open.
    /// </summary>
    public Patcher(Stream patchStream, Stream source, Stream target, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(patchStream);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);

        _patchStream = patchStream;
        _source = source;
        _targetStream = target;
        _leaveOpen = leaveOpen;
    }

    // Create patched rom and return its crc32 checksum
    public async Task<uint> ApplyPatch()
    {
        var patchName = _patchFile ?? "<stream>";
        using var bps = _patchStream is not null
            ? await Bps.Create(_patchStream, _leaveOpen)
            : await Bps.Create(_patchFile!);

        if (!bps.IsValid())
            throw new ArgumentException("Invalid BPS file", patchName);

        // Verify source
        var sourceChecksum = await ComputeChecksum(_source);
        if (bps.SourceChecksum != sourceChecksum)
            throw new ArgumentException("Invalid source ROM");

        if (_targetStream is not null)
            return await ApplyActions(bps, _source, _targetStream, "<stream>");

        try
        {
            await using var target = File.Open(_targetRom!, FileMode.Create);
            return await ApplyActions(bps, _source, target, _targetRom!);
        }
        catch (PatchException)
        {
            File.Delete(_targetRom!);
            throw;
        }
    }

    public static async Task<uint> GetSourceCrc32(string patchFile)
    {
        using var bps = await Bps.Create(patchFile);
        return bps.SourceChecksum;
    }

    public static async Task<uint> GetSourceCrc32(Stream patchStream)
    {
        ArgumentNullException.ThrowIfNull(patchStream);
        patchStream.Seek(0, SeekOrigin.Begin);
        using var bps = await Bps.Create(patchStream, leaveOpen: true);
        patchStream.Seek(0, SeekOrigin.Begin);
        return bps.SourceChecksum;
    }

    public static async Task<uint> ComputeChecksum(Stream stream)
    {
        stream.Seek(0, SeekOrigin.Begin);

        var crc32 = new Crc32();
        await crc32.AppendAsync(stream);
        stream.Seek(0, SeekOrigin.Begin);

        return crc32.GetCurrentHashAsUInt32();
    }

    private static async Task<uint> ApplyActions(Bps bps, Stream source, Stream target, string targetName)
    {
        target.Seek(0, SeekOrigin.Begin);

        var sourceStream = new BpsStream(source);
        var targetStream = new BpsStream(target);

        while (bps.HasNext())
        {
            var action = await bps.Next();
            await action.Apply(sourceStream, targetStream);
        }

        var targetChecksum = await ComputeChecksum(target);
        if (targetChecksum == bps.TargetChecksum) return targetChecksum;

        throw new PatchException(
            $"Generated invalid patched ROM '{targetName}': expected CRC32 {bps.TargetChecksum:X8}, got {targetChecksum:X8}.");
    }
}