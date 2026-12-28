using RetroHunter.Models;
using RetroHunter.Services;
using RetroHunter.ViewModels;

namespace RetroHunter.Tests.ViewModelsTests;

public class MainViewModelTests
{
    private sealed class Fixture
    {
        public FakeDbContext DbContext { get; } = new();
        public FakeRaClient RaClient { get; } = new();
        public FakeSettingsManager SettingsManager { get; } = new();
        public FakeRomStorageService RomStorage { get; } = new();
        public FakeImageLoader ImageLoader { get; } = new();
        public FakeDialogService DialogService { get; } = new();
        public FakeLauncherService LauncherService { get; } = new();
        public FakePatchService PatchService { get; } = new();
        public FakeRomCompressionWorkflow CompressionWorkflow { get; } = new();

        public MainViewModel CreateViewModel() => new(
            DbContext,
            RaClient,
            SettingsManager,
            RomStorage,
            ImageLoader,
            DialogService,
            LauncherService,
            PatchService,
            CompressionWorkflow);
    }

    [Fact]
    public async Task OpenDatabaseCommand_Accepted_LoadsProjectAndRefreshesModel()
    {
        var f = new Fixture();
        f.DialogService.NewProjectResult = new NewProjectDialogResult(false, "/tmp/my.json", NewProject: true);
        f.SettingsManager.Settings.RaName = "Player1";
        var vm = f.CreateViewModel();

        await vm.OpenDatabaseCommand.ExecuteAsync(null);

        Assert.Equal(1, f.DialogService.ShowNewProjectCallCount);
        Assert.Equal(1, f.DbContext.LoadModelCallCount);
        Assert.Equal("/tmp/my.json", f.DbContext.LastLoadedPath);
        Assert.True(f.DbContext.LastLoadedIsNew);
        Assert.Single(f.ImageLoader.WebRequests);
        Assert.Equal("TestUser", vm.UserProfile.User);
    }

    [Fact]
    public async Task OpenDatabaseCommand_Canceled_DoesNotLoadProject()
    {
        var f = new Fixture();
        f.DialogService.NewProjectResult = new NewProjectDialogResult(true, string.Empty, false);
        var vm = f.CreateViewModel();

        await vm.OpenDatabaseCommand.ExecuteAsync(null);

        Assert.Equal(1, f.DialogService.ShowNewProjectCallCount);
        Assert.Equal(0, f.DbContext.LoadModelCallCount);
    }

    [Fact]
    public async Task OpenDatabaseCommand_LoadThrows_ShowsErrorDialog()
    {
        var f = new Fixture();
        f.DialogService.NewProjectResult = new NewProjectDialogResult(false, "/tmp/bad.json", false);
        f.DbContext.LoadModelException = new IOException("corrupt db");
        var vm = f.CreateViewModel();

        await vm.OpenDatabaseCommand.ExecuteAsync(null);

        Assert.Single(f.DialogService.Errors);
        Assert.Equal("Failed to load project", f.DialogService.Errors[0].Title);
        Assert.Equal("corrupt db", f.DialogService.Errors[0].Message);
    }

    [Fact]
    public async Task LoadModelCommand_EmptyFilePath_AndCanceled_ClosesCurrentWindow()
    {
        var f = new Fixture();
        f.DialogService.NewProjectResult = new NewProjectDialogResult(true, string.Empty, false);
        var vm = f.CreateViewModel();

        await vm.LoadModelCommand.ExecuteAsync(null);

        Assert.Equal(1, f.DialogService.ShowNewProjectCallCount);
        Assert.Equal(1, f.DialogService.CloseCurrentWindowCallCount);
        Assert.Equal(0, f.DbContext.LoadModelCallCount);
    }

    [Fact]
    public async Task ConfigureCommand_Canceled_DoesNotSaveOrMigrate()
    {
        var f = new Fixture();
        f.DbContext.FilePath = "/tmp/db.json";
        f.DialogService.ConfigureResult = false;
        var vm = f.CreateViewModel();

        await vm.ConfigureCommand.ExecuteAsync(null);

        Assert.Equal(1, f.DialogService.ShowConfigureCallCount);
        Assert.Equal(0, f.SettingsManager.SaveCount);
        Assert.Equal(0, f.DbContext.ValidateRomsCallCount);
        Assert.Equal(0, f.DbContext.SaveChangesCallCount);
        Assert.Equal(0, f.DbContext.MigrateCallCount);
    }

    [Fact]
    public async Task ConfigureCommand_SavedWithDirStyleChange_MigratesValidatesAndSaves()
    {
        var f = new Fixture();
        f.DbContext.FilePath = "/tmp/db.json";
        f.DbContext.UserConfig.DirStructureStyle = DirStructureStyle.Retroachievements;
        f.DialogService.ConfigureResult = true;

        // Simulate ConfigureDialog changing DirStructureStyle before returning true
        var dialogService = new CallbackDialogService(() =>
        {
            f.DbContext.UserConfig.DirStructureStyle = DirStructureStyle.EmuDeck;
            return true;
        });

        var vm = new MainViewModel(
            f.DbContext, f.RaClient, f.SettingsManager, f.RomStorage,
            f.ImageLoader, dialogService, f.LauncherService, f.PatchService, f.CompressionWorkflow);

        await vm.ConfigureCommand.ExecuteAsync(null);

        Assert.Equal(1, f.SettingsManager.SaveCount);
        Assert.Equal(1, f.DbContext.MigrateCallCount);
        Assert.Equal(1, f.DbContext.ValidateRomsCallCount);
        Assert.Equal(1, f.DbContext.SaveChangesCallCount);
        Assert.Equal(DirStructureStyle.EmuDeck, f.DbContext.UserConfig.DirStructureStyle);
    }

    [Fact]
    public async Task ConfigureCommand_MigrationThrows_RevertsDirStyleAndShowsError()
    {
        var f = new Fixture();
        f.DbContext.FilePath = "/tmp/db.json";
        f.DbContext.UserConfig.DirStructureStyle = DirStructureStyle.Retroachievements;
        f.DbContext.MigrateException = new IOException("disk full");

        var dialogService = new CallbackDialogService(() =>
        {
            f.DbContext.UserConfig.DirStructureStyle = DirStructureStyle.EmuDeck;
            return true;
        });

        var vm = new MainViewModel(
            f.DbContext, f.RaClient, f.SettingsManager, f.RomStorage,
            f.ImageLoader, dialogService, f.LauncherService, f.PatchService, f.CompressionWorkflow);

        await vm.ConfigureCommand.ExecuteAsync(null);

        Assert.Equal(DirStructureStyle.Retroachievements, f.DbContext.UserConfig.DirStructureStyle);
        Assert.Single(dialogService.Errors);
        Assert.Equal("Failed to migrate ROM directories", dialogService.Errors[0].Title);
        Assert.Equal(1, f.DbContext.ValidateRomsCallCount);
        Assert.Equal(1, f.DbContext.SaveChangesCallCount);
    }

    [Fact]
    public async Task FetchRaDataCommand_FetchesOnlyStaleSystems_SavesAndShowsInfo()
    {
        var f = new Fixture();
        f.DbContext.FilePath = "/tmp/db.json";
        var staleSystem = new GameSystem(GameSystemData.GameSystemType.SuperNintendo) { LastUpdate = DateTime.UtcNow.AddDays(-10) };
        var freshSystem = new GameSystem(GameSystemData.GameSystemType.Nes) { LastUpdate = DateTime.UtcNow.AddDays(-1) };
        f.DbContext.Systems.AddRange([staleSystem, freshSystem]);
        var vm = f.CreateViewModel();

        await vm.FetchRaDataCommand.ExecuteAsync(null);

        Assert.Single(f.RaClient.FetchedSystems);
        Assert.Same(staleSystem, f.RaClient.FetchedSystems[0]);
        Assert.Equal(1, f.DbContext.SyncGamesCallCount);
        Assert.Equal(1, f.DbContext.SaveChangesCallCount);
        Assert.Single(f.DialogService.Infos);
        Assert.Empty(vm.StatusMessage);
        Assert.Equal(0, vm.ProgressValue);
        Assert.False(vm.ProgressIndeterminate);
    }

    [Fact]
    public async Task FetchRaDataCommand_Error_ShowsErrorDialogAndResetsProgress()
    {
        var f = new Fixture();
        f.DbContext.FilePath = "/tmp/db.json";
        f.DbContext.Systems.Add(new GameSystem(GameSystemData.GameSystemType.SuperNintendo) { LastUpdate = DateTime.UtcNow.AddDays(-10) });
        f.RaClient.FetchGamesException = new HttpRequestException("offline");
        var vm = f.CreateViewModel();

        await vm.FetchRaDataCommand.ExecuteAsync(null);

        Assert.Single(f.DialogService.Errors);
        Assert.Equal("Failed to fetch RetroAchievement data", f.DialogService.Errors[0].Title);
        Assert.Equal(0, f.DbContext.SaveChangesCallCount);
        Assert.Empty(vm.StatusMessage);
        Assert.False(vm.ProgressIndeterminate);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task GenerateSetsCommand_ReportsOutcomeAndSaves(bool succeeded, bool expectInfo)
    {
        var f = new Fixture();
        f.DbContext.FilePath = "/tmp/db.json";
        f.DialogService.RomSetGeneratorOutcome = new RomSetGeneratorDialogOutcome(
            succeeded,
            new RomSetGeneratorResult { AddedRoms = 5, RemovedRoms = 2 });
        var vm = f.CreateViewModel();

        await vm.GenerateSetsCommand.ExecuteAsync(null);

        Assert.Equal(1, f.DialogService.ShowRomSetGeneratorCallCount);
        Assert.Equal(1, f.DbContext.SaveChangesCallCount);
        if (expectInfo)
        {
            Assert.Single(f.DialogService.Infos);
            Assert.Contains("5", f.DialogService.Infos[0].Message);
            Assert.Contains("2", f.DialogService.Infos[0].Message);
            Assert.Empty(f.DialogService.Errors);
        }
        else
        {
            Assert.Single(f.DialogService.Errors);
            Assert.Contains("5", f.DialogService.Errors[0].Message);
            Assert.Contains("2", f.DialogService.Errors[0].Message);
            Assert.Empty(f.DialogService.Infos);
        }
    }

    [Fact]
    public async Task FetchUserProfileCommand_EmptyUsername_SkipsCall()
    {
        var f = new Fixture();
        f.SettingsManager.Settings.RaName = string.Empty;
        var vm = f.CreateViewModel();

        await vm.FetchUserProfileCommand.ExecuteAsync(null);

        Assert.Empty(f.ImageLoader.WebRequests);
        Assert.Empty(f.DialogService.Errors);
    }

    [Fact]
    public async Task FetchUserProfileCommand_Failure_ShowsErrorDialog()
    {
        var f = new Fixture();
        f.SettingsManager.Settings.RaName = "User";
        f.RaClient.UserProfileException = new InvalidOperationException("unauthorized");
        var vm = f.CreateViewModel();

        await vm.FetchUserProfileCommand.ExecuteAsync(null);

        Assert.Single(f.DialogService.Errors);
        Assert.Equal("Failed to update user profile", f.DialogService.Errors[0].Title);
    }

    [Fact]
    public async Task ApplyPatchAsync_AndCompressRomAsync_DelegateToWorkflowsAndResetProgress()
    {
        var f = new Fixture();
        var vm = f.CreateViewModel();
        var rom = new Rom { Hash = "abc", RaName = "Test (USA)" };

        await vm.ApplyPatchAsync(rom);
        Assert.Same(rom, Assert.Single(f.PatchService.PatchedRoms));
        Assert.Empty(vm.StatusMessage);
        Assert.Equal(0, vm.ProgressValue);
        Assert.False(vm.ProgressIndeterminate);

        await vm.CompressRomAsync(rom);
        Assert.Same(rom, Assert.Single(f.CompressionWorkflow.CompressedRoms));
        Assert.Empty(vm.StatusMessage);
        Assert.Equal(0, vm.ProgressValue);
        Assert.False(vm.ProgressIndeterminate);
    }

    [Fact]
    public void ScopedTaskProgress_ReportTaskProgressUpdate_UpdatesOnlyProvidedFields()
    {
        var vm = new MainViewModel();
        using var progress = new ScopedTaskProgress(vm, "Start", 0);

        progress.Report(new TaskProgressUpdate(Message: "Step 1"));
        Assert.Equal("Step 1", vm.StatusMessage);
        Assert.True(vm.ProgressIndeterminate);

        progress.Report(new TaskProgressUpdate(Value: 75, Indeterminate: false));
        Assert.Equal("Step 1", vm.StatusMessage);
        Assert.Equal(75, vm.ProgressValue);
        Assert.False(vm.ProgressIndeterminate);
    }

    private sealed class CallbackDialogService(Func<bool> onConfigure) : IDialogService
    {
        public List<(string Title, string Message)> Errors { get; } = [];

        public Task ShowErrorAsync(string title, string message)
        {
            Errors.Add((title, message));
            return Task.CompletedTask;
        }

        public Task ShowInfoAsync(string title, string message) => Task.CompletedTask;
        public void CloseCurrentWindow() { }
        public Task<NewProjectDialogResult> ShowNewProjectDialogAsync() =>
            Task.FromResult(new NewProjectDialogResult(true, string.Empty, false));
        public Task<bool> ShowConfigureDialogAsync() => Task.FromResult(onConfigure());
        public Task<RomSetGeneratorDialogOutcome> ShowRomSetGeneratorDialogAsync() =>
            Task.FromResult(new RomSetGeneratorDialogOutcome(true, new RomSetGeneratorResult()));
        public Task<FileInfo?> ShowPatchSelectDialogAsync(IEnumerable<FileInfo> patches) =>
            Task.FromResult<FileInfo?>(null);
    }
}
