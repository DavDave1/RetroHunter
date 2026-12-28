using System.IO;
using System.Threading.Tasks;

namespace RetroHunter.Services;

public interface ILauncherService
{
    Task<bool> OpenDirectoryAsync(DirectoryInfo directory);
}
