using System.Threading.Tasks;
using RetroHunter.Models;
using RetroHunter.Services;

namespace RetroHunter.ViewModels;

public interface IRomItemHost
{
    IRomStorageService RomStorage { get; }
    ILauncherService LauncherService { get; }
    IDialogService DialogService { get; }

    Task ApplyPatchAsync(Rom rom);
    Task CompressRomAsync(Rom rom);
    Task SaveChangesAsync();
}

public interface IGameLibraryHost : IRomItemHost
{
    IImageLoader ImageLoader { get; }
}
