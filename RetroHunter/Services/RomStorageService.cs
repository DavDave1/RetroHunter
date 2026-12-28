using System.IO;
using System.Linq;
using RetroHunter.Models;
using SharpCompress.Archives;
using SharpCompress.Archives.Zip;
using SharpCompress.Common;

namespace RetroHunter.Services;

public class RomStorageService : IRomStorageService
{
    public static RomStorageService Default { get; } = new();

    public string GetAbsolutePath(RomFile romFile)
    {
        return RomPathResolver.GetAbsolutePath(romFile);
    }

    public bool Exists(RomFile romFile)
    {
        var path = GetAbsolutePath(romFile);
        return !string.IsNullOrEmpty(path) && Path.Exists(path);
    }

    public bool Exists(Rom rom)
    {
        return rom.Game != null && rom.RomFiles.Count > 0 && rom.RomFiles.All(Exists);
    }

    public bool HasValidRom(Game game)
    {
        return game.Roms.Any(Exists);
    }

    public long GetSize(RomFile romFile)
    {
        return new FileInfo(GetAbsolutePath(romFile)).Length;
    }

    public long GetSize(Rom rom)
    {
        return rom.Game == null ? 0 : rom.RomFiles.Sum(GetSize);
    }

    public bool IsCompressed(RomFile romFile)
    {
        return RomPathResolver.IsCompressed(romFile);
    }

    public bool IsCompressed(string filePath)
    {
        return RomPathResolver.IsCompressed(filePath);
    }

    public RomFileStream OpenStream(RomFile romFile)
    {
        return new RomFileStream(GetAbsolutePath(romFile));
    }

    public void Compress(RomFile romFile)
    {
        var uncompressedRomPath = GetAbsolutePath(romFile);
        var compressedRomPath = Path.ChangeExtension(uncompressedRomPath, ".zip");

        if (Path.Exists(compressedRomPath)) File.Delete(compressedRomPath);

        try
        {
            using var archive = ZipArchive.CreateArchive();
            archive.AddEntry(Path.GetFileName(uncompressedRomPath), uncompressedRomPath);
            archive.SaveTo(compressedRomPath, CompressionType.Deflate);
        }
        catch
        {
            if (File.Exists(compressedRomPath)) File.Delete(compressedRomPath);
            throw;
        }

        romFile.FilePath = Path.ChangeExtension(romFile.FilePath, ".zip");
        File.Delete(uncompressedRomPath);
    }
}