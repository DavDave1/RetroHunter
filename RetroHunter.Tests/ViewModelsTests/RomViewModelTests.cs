using RetroHunter.Models;
using RetroHunter.ViewModels;

namespace RetroHunter.Tests.ViewModelsTests;

public class RomViewModelTests
{
    [Fact]
    public async Task ApplyPatchCommand_DelegatesToHost_RefreshesStatusAndNotifiesParent()
    {
        var storage = new FakeRomStorageService();
        var host = new FakeGameLibraryHost
        {
            RomStorage = storage,
            OnApplyPatch = r =>
            {
                r.RomFiles.Add(new RomFile { FilePath = "game.sfc" });
                storage.ExistingRoms.Add(r);
            }
        };
        var rom = new Rom { Hash = "h1", RaName = "Game (USA)", PatchUrl = "https://example.com/p.zip" };
        var statusChanged = 0;
        var vm = new RomViewModel(host, rom, () => statusChanged++);

        Assert.True(vm.HasPatch);
        Assert.False(vm.IsRomLinked);
        Assert.False(vm.IsRomValid);

        await vm.ApplyPatchCommand.ExecuteAsync(null);

        Assert.Same(rom, Assert.Single(host.PatchedRoms));
        Assert.True(vm.IsRomLinked);
        Assert.True(vm.IsRomValid);
        Assert.Equal(1, statusChanged);
    }

    [Fact]
    public async Task CompressCommand_DelegatesToHost_RefreshesStatusAndNotifiesParent()
    {
        var storage = new FakeRomStorageService();
        var rom = new Rom { Hash = "h1", RaName = "Game (USA)", RomFiles = [new RomFile { FilePath = "game.iso" }] };
        storage.ExistingRoms.Add(rom);
        var host = new FakeGameLibraryHost
        {
            RomStorage = storage,
            OnCompressRom = r => r.RomFiles[0].FilePath = "game.chd"
        };
        var statusChanged = 0;
        var vm = new RomViewModel(host, rom, () => statusChanged++);

        await vm.CompressCommand.ExecuteAsync(null);

        Assert.Same(rom, Assert.Single(host.CompressedRoms));
        Assert.Equal("game.chd", rom.RomFiles[0].FilePath);
        Assert.Equal(1, statusChanged);
    }

    [Fact]
    public async Task OpenInExplorerCommand_OpensRomDirectoryViaLauncher()
    {
        var launcher = new FakeLauncherService();
        var storage = new FakeRomStorageService();
        var romFile = new RomFile { FilePath = "game.sfc" };
        storage.AbsolutePaths[romFile] = "/tmp/roms/snes/game.sfc";
        var rom = new Rom { Hash = "h1", RaName = "Game (USA)", RomFiles = [romFile] };
        var host = new FakeGameLibraryHost { LauncherService = launcher, RomStorage = storage };
        var vm = new RomViewModel(host, rom);

        await vm.OpenInExplorerCommand.ExecuteAsync(null);

        var opened = Assert.Single(launcher.OpenedDirectories);
        Assert.Equal("/tmp/roms/snes", opened.FullName);
    }

    [Fact]
    public async Task OpenInExplorerCommand_EmptyRomFiles_DoesNothing()
    {
        var launcher = new FakeLauncherService();
        var rom = new Rom { Hash = "h1", RaName = "Game (USA)" };
        var host = new FakeGameLibraryHost { LauncherService = launcher };
        var vm = new RomViewModel(host, rom);

        await vm.OpenInExplorerCommand.ExecuteAsync(null);

        Assert.Empty(launcher.OpenedDirectories);
    }

    [Fact]
    public async Task DeleteRomCommand_MissingFile_ReportsErrorViaDialogService()
    {
        var dialogs = new FakeDialogService();
        var storage = new FakeRomStorageService();
        var romFile = new RomFile { FilePath = "missing.sfc" };
        storage.AbsolutePaths[romFile] = Path.Combine(Path.GetTempPath(), $"does-not-exist-{Guid.NewGuid():N}.sfc");
        var rom = new Rom { Hash = "h1", RaName = "Missing (USA)", RomFiles = [romFile] };
        var host = new FakeGameLibraryHost { DialogService = dialogs, RomStorage = storage };
        var vm = new RomViewModel(host, rom);

        await vm.DeleteRomCommand.ExecuteAsync(null);

        Assert.Single(dialogs.Errors);
        Assert.Equal("Failed to delete ROM file", dialogs.Errors[0].Title);
        Assert.DoesNotContain("${", dialogs.Errors[0].Message);
    }

    [Fact]
    public async Task GameViewModel_LoadDetails_UsesInjectedImageLoader()
    {
        var imageLoader = new FakeImageLoader();
        var host = new FakeGameLibraryHost { ImageLoader = imageLoader };
        var game = new Game
        {
            Name = "Chrono Trigger",
            IconUrl = "https://example.com/icon.png",
            Roms = [new Rom { Hash = "h1", RaName = "Chrono Trigger (USA)" }]
        };
        var vm = new GameViewModel(host, game);

        await vm.LoadDetails(TestContext.Current.CancellationToken);

        Assert.Equal([new Uri("https://example.com/icon.png")], imageLoader.WebRequests);
        Assert.Equal("No roms are linked to this game", vm.ToolTipText);
    }

    [Fact]
    public void GameSystemViewModel_CountsValidRomsUsingInjectedStorage()
    {
        var storage = new FakeRomStorageService();
        var rom1 = new Rom { Hash = "h1", RaName = "Game 1 (USA)" };
        var rom2 = new Rom { Hash = "h2", RaName = "Game 2 (USA)" };
        storage.ExistingRoms.Add(rom1);

        var system = new GameSystem(GameSystemData.GameSystemType.SuperNintendo)
        {
            Games =
            [
                new Game { Name = "Game 1", Roms = [rom1] },
                new Game { Name = "Game 2", Roms = [rom2] }
            ]
        };

        var host = new FakeGameLibraryHost { RomStorage = storage };
        var vm = new GameSystemViewModel(host, system);

        Assert.Equal($"{system.Name} (1 / 2)", vm.Title);
    }
}
