using RetroHunter.Models;

namespace RetroHunter.Services;

public interface IRomStorageService
{
    string GetAbsolutePath(RomFile romFile);
    bool Exists(RomFile romFile);
    bool Exists(Rom rom);
    bool HasValidRom(Game game);
    long GetSize(RomFile romFile);
    long GetSize(Rom rom);
    bool IsCompressed(RomFile romFile);
    bool IsCompressed(string filePath);
    RomFileStream OpenStream(RomFile romFile);
    void Compress(RomFile romFile);
}