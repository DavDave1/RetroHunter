using System.Collections.ObjectModel;
using RetroHunter.Models;
using RetroHunter.Persistence;
using RetroHunter.Services;
using RetroHunter.ViewModels;

namespace RetroHunter.Tests.ViewModelsTests;

public class ViewModelBugFixTests : IDisposable
{
    private readonly string _tempDir;

    public ViewModelBugFixTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"RetroHunterVmTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    private sealed class TestMainViewModel : MainViewModel
    {
        private readonly Func<Game, CancellationToken, Task>? _updateGameData;
        public int SaveChangesCallCount { get; private set; }

        public TestMainViewModel(
            IDbContext dbContext,
            IRaClient raClient,
            ISettingsManager settingsManager,
            IRomStorageService romStorageService,
            IImageLoader imageLoader,
            IDialogService dialogService,
            ILauncherService launcherService,
            IPatchService patchService,
            IRomCompressionWorkflow romCompressionWorkflow,
            Func<Game, CancellationToken, Task>? updateGameData = null)
            : base(dbContext, raClient, settingsManager, romStorageService, imageLoader, dialogService,
                launcherService, patchService, romCompressionWorkflow)
        {
            _updateGameData = updateGameData;
        }

        public override Task UpdateGameData(Game game, CancellationToken token)
        {
            return _updateGameData != null ? _updateGameData(game, token) : Task.CompletedTask;
        }

        public override async Task SaveChangesAsync()
        {
            SaveChangesCallCount++;
            await base.SaveChangesAsync();
        }
    }

    private static TestMainViewModel CreateTestMainViewModel(
        IDbContext dbContext,
        Func<Game, CancellationToken, Task>? updateGameData = null)
    {
        var settingsManager = new FakeSettingsManager();
        return new TestMainViewModel(
            dbContext,
            new RaClient(settingsManager),
            settingsManager,
            RomStorageService.Default,
            new FakeImageLoader(),
            new FakeDialogService(),
            new FakeLauncherService(),
            new FakePatchService(),
            new FakeRomCompressionWorkflow(),
            updateGameData);
    }

    private static Game CreateGame(string name)
    {
        return new Game
        {
            Name = name,
            IconUrl = string.Empty,
            Roms =
            [
                new Rom
                {
                    Hash = Guid.NewGuid().ToString("N"),
                    RaName = $"{name} (USA)"
                }
            ]
        };
    }

    [Fact]
    public void ConfigureDialogViewModel_Discard_DoesNotMutateUserConfigGameTypesFilter()
    {
        var context = new DbContext();
        context.UserConfig.GameTypesFilter = [GameType.Demo, GameType.Homebrew];
        var settings = new FakeSettingsManager();
        var vm = new ConfigureDialogViewModel(
            new FakeRaClient(), context, settings, new FakeDialogService(), new FakeFilePickerService());

        Assert.NotSame(context.UserConfig.GameTypesFilter, vm.SelectedGameTypesFilter);

        vm.SelectedGameTypesFilter.Remove(GameType.Demo);
        vm.SelectedGameTypesFilter.Add(GameType.Hack);
        vm.Discard();

        Assert.True(vm.WasCanceled);
        Assert.Equal([GameType.Demo, GameType.Homebrew], context.UserConfig.GameTypesFilter);
    }

    [Fact]
    public void ConfigureDialogViewModel_Save_PersistsClonedGameTypesFilter()
    {
        var context = new DbContext();
        context.UserConfig.GameTypesFilter = [GameType.Demo];
        var settings = new FakeSettingsManager();
        var vm = new ConfigureDialogViewModel(
            new FakeRaClient(), context, settings, new FakeDialogService(), new FakeFilePickerService());

        vm.SelectedGameTypesFilter.Add(GameType.Prototype);
        vm.Save();

        Assert.False(vm.WasCanceled);
        Assert.Equal([GameType.Demo, GameType.Prototype], context.UserConfig.GameTypesFilter);
        Assert.NotSame(vm.SelectedGameTypesFilter, context.UserConfig.GameTypesFilter);

        vm.SelectedGameTypesFilter.Clear();
        Assert.Equal([GameType.Demo, GameType.Prototype], context.UserConfig.GameTypesFilter);
    }

    [Fact]
    public void ScopedTaskProgress_SetCountZeroOrNegative_DoesNotProduceInfinityOrOverflow()
    {
        var vm = new MainViewModel();

        using (var progress = new ScopedTaskProgress(vm, "Working...", 0))
        {
            Assert.True(vm.ProgressIndeterminate);
            Assert.Equal(0, vm.ProgressValue);
            Assert.Equal("Working...", vm.StatusMessage);

            progress.Step();
            Assert.Equal(0, vm.ProgressValue);

            progress.SetCount(-3);
            Assert.True(vm.ProgressIndeterminate);
            progress.Step();
            Assert.Equal(0, vm.ProgressValue);

            progress.Report(new CompressProgress { Percent = 42.9f });
            Assert.Equal(42, vm.ProgressValue);
        }

        Assert.Equal(string.Empty, vm.StatusMessage);
        Assert.Equal(0, vm.ProgressValue);
        Assert.False(vm.ProgressIndeterminate);
    }

    [Fact]
    public void ScopedTaskProgress_SetCountPositive_StepsToCompletion()
    {
        var vm = new MainViewModel();

        using (var progress = new ScopedTaskProgress(vm, "Fetching...", 4))
        {
            Assert.False(vm.ProgressIndeterminate);
            Assert.Equal(0, vm.ProgressValue);

            progress.Step();
            Assert.Equal(25, vm.ProgressValue);

            progress.Step();
            progress.Step();
            progress.Step();
            Assert.Equal(100, vm.ProgressValue);
        }

        Assert.False(vm.ProgressIndeterminate);
        Assert.Equal(0, vm.ProgressValue);
        Assert.Equal(string.Empty, vm.StatusMessage);
    }

    [Fact]
    public void RomSetGeneratorDialogViewModel_Report_FiresPropertyChangedAcrossConsecutiveErrorsAndSnapshotsList()
    {
        var context = new DbContext();
        var settings = new FakeSettingsManager();
        var generator = new RomSetGenerator(context, new MatcherFactory(), settings);
        var vm = new RomSetGeneratorDialogViewModel(context, generator, new FakeDialogService());

        var exceptionsChangedCount = 0;
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(RomSetGeneratorDialogViewModel.Exceptions))
                exceptionsChangedCount++;
        };

        var sharedProgress = new RomSetGeneratorProgress
        {
            currentSystem = "SNES",
            currentFile = "game1.sfc",
            systemProgress = 25,
            totalProgress = 10
        };

        sharedProgress.exceptions.Add("Error 1");
        vm.Report(sharedProgress);

        Assert.Equal(1, exceptionsChangedCount);
        Assert.Equal(["Error 1"], vm.Exceptions);
        Assert.IsType<ObservableCollection<string>>(vm.Exceptions);

        // Reuse the same progress object and mutate its exceptions list in place (mirrors RomSetGenerator)
        sharedProgress.exceptions.Add("Error 2");
        Assert.Equal(["Error 1"], vm.Exceptions); // Snapshot is isolated from subsequent mutations

        sharedProgress.totalProgress = 50;
        vm.Report(sharedProgress);

        Assert.Equal(2, exceptionsChangedCount);
        Assert.Equal(["Error 1", "Error 2"], vm.Exceptions);
        Assert.Equal(50, vm.TotalProgress);

        // Reporting again without error list changes does not fire redundant PropertyChanged
        sharedProgress.totalProgress = 75;
        vm.Report(sharedProgress);

        Assert.Equal(2, exceptionsChangedCount);
        Assert.Equal(75, vm.TotalProgress);
    }

    [Fact]
    public void Uri_LocalPath_DecodesSpacesAndSpecialCharacters()
    {
        const string expectedPath = "/tmp/My ROMs (USA)/Game [1].json";
        var uri = new Uri(expectedPath);

        Assert.Contains("%20", uri.AbsolutePath);
        Assert.Equal(expectedPath, uri.LocalPath);
    }

    [Fact]
    public async Task MainViewModel_SelectedGameChanged_CancelsPreviousLoadAndSetsDetailGameToLatest()
    {
        var dbContext = new DbContext();

        var gameAStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gameACanceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gameBFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var gameA = CreateGame("Game A");
        var gameB = CreateGame("Game B");

        var vm = CreateTestMainViewModel(dbContext, async (game, ct) =>
        {
            if (game == gameA)
            {
                gameAStarted.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, ct);
                }
                catch (OperationCanceledException)
                {
                    gameACanceled.TrySetResult();
                    throw;
                }
            }
            else if (game == gameB)
            {
                await Task.Yield();
                gameBFinished.TrySetResult();
            }
        });

        var gameAVm = new GameViewModel(vm, gameA);
        var gameBVm = new GameViewModel(vm, gameB);

        var ct = TestContext.Current.CancellationToken;
        vm.SelectedGame = gameAVm;
        await gameAStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        vm.SelectedGame = gameBVm;
        await gameACanceled.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        await gameBFinished.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (vm.DetailGame != gameBVm && DateTime.UtcNow < deadline)
            await Task.Delay(10, ct);

        Assert.True(vm.HasSelectedGame);
        Assert.Same(gameBVm, vm.DetailGame);

        // Clearing selection cancels/clears DetailGame cleanly
        vm.SelectedGame = null;
        Assert.False(vm.HasSelectedGame);
        Assert.Null(vm.DetailGame);
    }

    [Fact]
    public async Task MainViewModel_SelectedGameChanged_HandlesExceptionsWithoutThrowing()
    {
        var dbContext = new DbContext();

        var threw = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var game = CreateGame("Broken Game");

        var vm = CreateTestMainViewModel(dbContext, (_, _) =>
        {
            threw.TrySetResult();
            throw new InvalidOperationException("Simulated RA API failure");
        });

        var gameVm = new GameViewModel(vm, game);
        vm.SelectedGame = gameVm;

        var ct = TestContext.Current.CancellationToken;
        await threw.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        await Task.Delay(50, ct);

        Assert.Null(vm.DetailGame);
    }

    [Fact]
    public async Task MainViewModel_SaveChangesAsync_AndRomDelete_PersistsDbContext()
    {
        var dbPath = Path.Combine(_tempDir, "test_db.json");
        var dbContext = new DbContext();
        await dbContext.LoadModelAsync(dbPath, newProject: true);

        var vm = CreateTestMainViewModel(dbContext);
        var system = dbContext.GetSystems().First();
        var game = CreateGame("Save Test Game");
        system.Games.Add(game);
        game.InitParents(system.Root!, system);

        await vm.SaveChangesAsync();
        Assert.True(File.Exists(dbPath));
        Assert.Equal(1, vm.SaveChangesCallCount);

        var gameVm = new GameViewModel(vm, game);
        var romVm = gameVm.Roms.Single();

        // Execute delete with no RomFiles on disk so MoveToTrash isn't invoked, verifying SaveChangesAsync is called
        await romVm.DeleteRomCommand.ExecuteAsync(null);

        Assert.Equal(2, vm.SaveChangesCallCount);
        Assert.False(romVm.IsRomLinked);
        Assert.False(romVm.IsRomValid);
        Assert.Empty(romVm.Rom.RomFiles);
    }
}
