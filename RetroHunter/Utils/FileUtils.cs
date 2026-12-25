using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.VisualBasic.FileIO;

namespace RetroHunter.Utils;

public static class FileUtils
{
    public static string UniquePath(string path)
    {
        var counter = 0;
        while (Path.Exists(path)) path = $"{path} ({counter++})";

        return path;
    }

    public static string FindTool(params string[] toolNames)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(pathEnv)) return string.Empty;

        var paths = pathEnv.Split(Path.PathSeparator);

        foreach (var toolName in toolNames)
        {
            var executableName = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? toolName + ".exe" : toolName;

            foreach (var path in paths)
            {
                var fullPath = Path.Combine(path, executableName);

                if (File.Exists(fullPath)) return fullPath;
            }
        }

        return string.Empty;
    }

    public static void MoveToTrash(string fileName)
    {
        if (!File.Exists(fileName) && !Directory.Exists(fileName)) throw new Exception($"File not found at {fileName}");

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            FileSystem.DeleteFile(
                fileName,
                UIOption.OnlyErrorDialogs,
                RecycleOption.SendToRecycleBin);
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            Process.Start("osascript", $"-e 'tell application \"Finder\" to delete POSIX file \"{fileName}\"'");
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux)) Process.Start("gio", $"trash \"{fileName}\"");
    }
}