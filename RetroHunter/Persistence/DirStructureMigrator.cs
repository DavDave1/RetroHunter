using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RetroHunter.Models;
using RetroHunter.Utils;

namespace RetroHunter.Persistence;

public interface IDirStructureMigrator
{
    void Migrate(UserConfig userConfig, IEnumerable<GameSystem> systems, DirStructureStyle oldStyle,
        DirStructureStyle newStyle);
}

public class DirStructureMigrator : IDirStructureMigrator
{
    public void Migrate(UserConfig userConfig, IEnumerable<GameSystem> systems, DirStructureStyle oldStyle,
        DirStructureStyle newStyle)
    {
        if (oldStyle == newStyle) return;

        var outputDir = userConfig.OutputRomsDirectory;
        if (!string.IsNullOrWhiteSpace(outputDir) && Directory.Exists(outputDir))
        {
            var systemsList = systems.ToList();
            var oldDirCounts = systemsList
                .GroupBy(s => s.GetDirName(oldStyle), StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

            var existingDirNames = Directory.EnumerateDirectories(outputDir)
                .Select(Path.GetFileName)
                .Where(n => n != null)
                .Select(n => n!)
                .ToHashSet(StringComparer.Ordinal);

            // First pass: split shared source directories (e.g. EmuDeck "nds" -> "Nintendo DS" + "Nintendo DSi")
            // by moving each system's tracked ROM files into its target directory.
            foreach (var system in systemsList)
            {
                var oldDirName = system.GetDirName(oldStyle);
                var newDirName = system.GetDirName(newStyle);
                if (oldDirName == newDirName || oldDirCounts[oldDirName] <= 1) continue;

                if (!existingDirNames.Contains(oldDirName)) continue;

                var oldDirPath = Path.Combine(outputDir, oldDirName);
                var newDirPath = Path.Combine(outputDir, newDirName);

                MoveSystemRomFiles(system, oldDirPath, newDirPath);
                existingDirNames.Add(newDirName);
            }

            foreach (var (oldDirName, count) in oldDirCounts)
            {
                if (count <= 1 || !existingDirNames.Contains(oldDirName)) continue;

                var oldDirPath = Path.Combine(outputDir, oldDirName);
                var oldDirInfo = new DirectoryInfo(oldDirPath);
                oldDirInfo.CleanEmptySubdirs();
                if (oldDirInfo.IsEmptyRecursive())
                {
                    oldDirInfo.Delete(true);
                    existingDirNames.Remove(oldDirName);
                }
            }

            // Second pass: rename unique source directories or merge when target already exists
            // (e.g. "Nintendo DS" + "Nintendo DSi" -> "nds", or case-only renames like "SNES" <-> "snes").
            foreach (var system in systemsList)
            {
                var oldDirName = system.GetDirName(oldStyle);
                var newDirName = system.GetDirName(newStyle);
                if (oldDirName == newDirName || oldDirCounts[oldDirName] > 1) continue;

                if (!existingDirNames.Contains(oldDirName)) continue;

                var oldDirPath = Path.Combine(outputDir, oldDirName);
                var newDirPath = Path.Combine(outputDir, newDirName);
                var isCaseOnlyRename = string.Equals(oldDirName, newDirName, StringComparison.OrdinalIgnoreCase);

                if (existingDirNames.Contains(newDirName))
                {
                    MergeDirectory(oldDirPath, newDirPath);
                    existingDirNames.Remove(oldDirName);
                }
                else if (isCaseOnlyRename)
                {
                    var tempDirPath = FileUtils.UniquePath(Path.Combine(outputDir, $".tmp_{Guid.NewGuid():N}"));
                    Directory.Move(oldDirPath, tempDirPath);
                    Directory.Move(tempDirPath, newDirPath);
                    existingDirNames.Remove(oldDirName);
                    existingDirNames.Add(newDirName);
                }
                else
                {
                    Directory.Move(oldDirPath, newDirPath);
                    existingDirNames.Remove(oldDirName);
                    existingDirNames.Add(newDirName);
                }
            }
        }

        userConfig.DirStructureStyle = newStyle;
    }

    private static void MoveSystemRomFiles(GameSystem system, string oldDirPath, string newDirPath)
    {
        var romFiles = system.Games
            .SelectMany(g => g.Roms)
            .SelectMany(r => r.RomFiles);

        foreach (var romFile in romFiles)
        {
            var sourcePath = Path.Combine(oldDirPath, romFile.FilePath);
            if (!File.Exists(sourcePath)) continue;

            var destPath = Path.Combine(newDirPath, romFile.FilePath);
            var destDir = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);

            if (!File.Exists(destPath)) File.Move(sourcePath, destPath);
        }
    }

    private static void MergeDirectory(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);

        foreach (var filePath in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var relativePath = Path.GetRelativePath(sourceDir, filePath);
            var destFilePath = Path.Combine(destDir, relativePath);
            var destFileDir = Path.GetDirectoryName(destFilePath);
            if (!string.IsNullOrEmpty(destFileDir)) Directory.CreateDirectory(destFileDir);

            if (!File.Exists(destFilePath)) File.Move(filePath, destFilePath);
        }

        var sourceDirInfo = new DirectoryInfo(sourceDir);
        sourceDirInfo.CleanEmptySubdirs();
        if (sourceDirInfo.IsEmptyRecursive()) sourceDirInfo.Delete(true);
    }
}