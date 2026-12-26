using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace RetroHunter.Services;

public interface IProcessRunner
{
    Task<int> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        Action<string>? onStandardOutput = null,
        Action<string>? onStandardError = null);
}

public sealed class SystemProcessRunner : IProcessRunner
{
    public async Task<int> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        Action<string>? onStandardOutput = null,
        Action<string>? onStandardError = null)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            RedirectStandardOutput = onStandardOutput != null,
            RedirectStandardError = onStandardError != null,
            CreateNoWindow = true
        };

        foreach (var arg in arguments)
            startInfo.ArgumentList.Add(arg);

        using var process = new Process
        {
            StartInfo = startInfo,
            EnableRaisingEvents = true
        };

        TaskCompletionSource? stdoutDone = null;
        if (onStandardOutput != null)
        {
            stdoutDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data == null)
                    stdoutDone.TrySetResult();
                else
                    onStandardOutput(e.Data);
            };
        }

        TaskCompletionSource? stderrDone = null;
        if (onStandardError != null)
        {
            stderrDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data == null)
                    stderrDone.TrySetResult();
                else
                    onStandardError(e.Data);
            };
        }

        if (!process.Start())
            throw new InvalidOperationException($"Failed to start {Path.GetFileName(fileName)} process");

        if (onStandardOutput != null)
            process.BeginOutputReadLine();

        if (onStandardError != null)
            process.BeginErrorReadLine();

        await process.WaitForExitAsync();

        if (stdoutDone != null)
            await stdoutDone.Task;

        if (stderrDone != null)
            await stderrDone.Task;

        return process.ExitCode;
    }
}
