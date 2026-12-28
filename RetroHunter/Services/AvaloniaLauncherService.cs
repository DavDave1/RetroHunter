using System.IO;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;

namespace RetroHunter.Services;

public sealed class AvaloniaLauncherService : ILauncherService
{
    public async Task<bool> OpenDirectoryAsync(DirectoryInfo directory)
    {
        var window = AvaloniaWindowProvider.GetMainWindow();
        if (window == null)
            return false;

        return await window.Launcher.LaunchDirectoryInfoAsync(directory);
    }
}
