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
        var basePath = path;
        var candidate = basePath;
        var counter = 0;
        while (Path.Exists(candidate)) candidate = $"{basePath} ({counter++})";

        return candidate;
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
        {
            if (Directory.Exists(fileName))
                FileSystem.DeleteDirectory(
                    fileName,
                    UIOption.OnlyErrorDialogs,
                    RecycleOption.SendToRecycleBin);
            else
                FileSystem.DeleteFile(
                    fileName,
                    UIOption.OnlyErrorDialogs,
                    RecycleOption.SendToRecycleBin);
            return;
        }

        var startInfo = new ProcessStartInfo { UseShellExecute = false };
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            startInfo.FileName = "osascript";
            startInfo.ArgumentList.Add("-e");
            startInfo.ArgumentList.Add("on run argv");
            startInfo.ArgumentList.Add("-e");
            startInfo.ArgumentList.Add("tell application \"Finder\" to delete POSIX file (item 1 of argv)");
            startInfo.ArgumentList.Add("-e");
            startInfo.ArgumentList.Add("end run");
            startInfo.ArgumentList.Add("--");
            startInfo.ArgumentList.Add(Path.GetFullPath(fileName));
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            startInfo.FileName = "gio";
            startInfo.ArgumentList.Add("trash");
            startInfo.ArgumentList.Add("--");
            startInfo.ArgumentList.Add(fileName);
        }
        else
        {
            throw new PlatformNotSupportedException($"MoveToTrash is not supported on {RuntimeInformation.OSDescription}");
        }

        using var process = Process.Start(startInfo)
                            ?? throw new Exception($"Failed to start {startInfo.FileName} to move {fileName} to trash");
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new Exception($"Failed to move {fileName} to trash ({startInfo.FileName} exited with code {process.ExitCode})");
    }
}