using System;
using System.IO;
using RetroHunter.Models;

namespace RetroHunter.Services;

public static class RomPathResolver
{
    public static string GetBasePath(RomFile romFile)
    {
        return GetBasePath(romFile.Rom?.Game?.Root?.UserConfig, romFile.Rom?.Game?.GameSystem);
    }

    public static string GetBasePath(UserConfig? userConfig, GameSystem? gameSystem)
    {
        if (userConfig == null || gameSystem == null)
            return string.Empty;

        return Path.Combine(userConfig.OutputRomsDirectory, gameSystem.GetDirName(userConfig.DirStructureStyle));
    }

    public static string GetAbsolutePath(RomFile romFile)
    {
        return GetAbsolutePath(romFile.Rom?.Game?.Root?.UserConfig, romFile.Rom?.Game?.GameSystem, romFile.FilePath);
    }

    public static string GetAbsolutePath(UserConfig? userConfig, GameSystem? gameSystem, string filePath)
    {
        var combined = Path.Combine(GetBasePath(userConfig, gameSystem), filePath);
        return string.IsNullOrEmpty(combined) ? string.Empty : Path.GetFullPath(combined);
    }

    public static bool IsCompressed(RomFile romFile)
    {
        return IsCompressed(romFile.FilePath);
    }

    public static bool IsCompressed(string filePath)
    {
        return string.Equals(Path.GetExtension(filePath), ".zip", StringComparison.OrdinalIgnoreCase);
    }
}