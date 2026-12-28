using RetroHunter.Models;
using RetroHunter.Services;
using RetroHunter.ViewModels;

namespace RetroHunter.Tests.ViewModelsTests;

public class DialogViewModelsTests
{
    private sealed class TestConfigureDialogViewModel(
        IRaClient raClient,
        FakeDbContext context,
        ISettingsManager settingsManager,
        IDialogService dialogService,
        IFilePickerService filePickerService,
        Func<string[], string>? findTool = null)
        : ConfigureDialogViewModel(raClient, context, settingsManager, dialogService, filePickerService)
    {
        protected override string FindTool(params string[] executableNames) =>
            findTool != null ? findTool(executableNames) : string.Empty;
    }

    [Fact]
    public async Task ConfigureDialogViewModel_BrowseFolders_UpdatesPathsWhenSelected()
    {
        var context = new FakeDbContext();
        var picker = new FakeFilePickerService { OpenFolderResult = "/roms/input" };
        var vm = new ConfigureDialogViewModel(
            new FakeRaClient(), context, new FakeSettingsManager(), new FakeDialogService(), picker);

        await vm.BrowseInputRomsDirectoryCommand.ExecuteAsync(null);
        Assert.Equal("/roms/input", vm.InputRomsDirectory);

        picker.OpenFolderResult = "/roms/output";
        await vm.BrowseOutputRomsDirectoryCommand.ExecuteAsync(null);
        Assert.Equal("/roms/output", vm.OutputRomsDirectory);

        // Canceled picker keeps previous value
        picker.OpenFolderResult = null;
        await vm.BrowseOutputRomsDirectoryCommand.ExecuteAsync(null);
        Assert.Equal("/roms/output", vm.OutputRomsDirectory);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConfigureDialogViewModel_TestLogin_ShowsExpectedDialog(bool succeeds)
    {
        var raClient = new FakeRaClient { LoginResult = succeeds };
        var dialogs = new FakeDialogService();
        var vm = new ConfigureDialogViewModel(
            raClient, new FakeDbContext(), new FakeSettingsManager(), dialogs, new FakeFilePickerService())
        {
            UserName = "alice",
            RaApiKey = "secret"
        };

        await vm.TestLoginCommand.ExecuteAsync(null);

        Assert.Equal(1, raClient.TestLoginCallCount);
        Assert.Equal(("alice", "secret"), raClient.LastLoginArgs);
        if (succeeds)
        {
            Assert.Single(dialogs.Infos);
            Assert.Empty(dialogs.Errors);
        }
        else
        {
            Assert.Single(dialogs.Errors);
            Assert.Empty(dialogs.Infos);
        }
    }

    [Fact]
    public async Task ConfigureDialogViewModel_DetectTools_HandlesFoundAndNotFound()
    {
        var dialogs = new FakeDialogService();
        var found = false;
        var vm = new TestConfigureDialogViewModel(
            new FakeRaClient(), new FakeDbContext(), new FakeSettingsManager(), dialogs, new FakeFilePickerService(),
            names => found ? $"/usr/bin/{names[0]}" : string.Empty);

        await vm.DetectChdmanCommand.ExecuteAsync(null);
        await vm.DetectDolphinToolCommand.ExecuteAsync(null);
        Assert.Equal(2, dialogs.Errors.Count);
        Assert.Empty(vm.ChdmanExePath);
        Assert.Empty(vm.DolphinToolExePath);

        found = true;
        await vm.DetectChdmanCommand.ExecuteAsync(null);
        await vm.DetectDolphinToolCommand.ExecuteAsync(null);
        Assert.Equal(2, dialogs.Infos.Count);
        Assert.Equal("/usr/bin/chdman", vm.ChdmanExePath);
        Assert.Equal("/usr/bin/DolphinTool", vm.DolphinToolExePath);
    }

    [Fact]
    public void ConfigureDialogViewModel_SaveAndDiscard_RaiseCloseRequested()
    {
        var vm = new ConfigureDialogViewModel(
            new FakeRaClient(), new FakeDbContext(), new FakeSettingsManager(), new FakeDialogService(), new FakeFilePickerService());
        var closeCount = 0;
        vm.CloseRequested += () => closeCount++;

        vm.SaveCommand.Execute(null);
        Assert.False(vm.WasCanceled);
        Assert.Equal(1, closeCount);

        vm.DiscardCommand.Execute(null);
        Assert.True(vm.WasCanceled);
        Assert.Equal(2, closeCount);
    }

    [Fact]
    public async Task NewProjectDialogViewModel_OpenExisting_UpdatesSettingsAndCloses()
    {
        var settings = new FakeSettingsManager();
        var picker = new FakeFilePickerService();
        picker.OpenFileResults.Enqueue("/projects/existing.json");
        var vm = new NewProjectDialogViewModel(settings, picker);
        var closed = false;
        vm.CloseRequested += () => closed = true;

        await vm.OpenExistingCommand.ExecuteAsync(null);

        Assert.True(closed);
        Assert.False(vm.WasCanceled);
        Assert.False(vm.NewProject);
        Assert.Equal("/projects/existing.json", vm.ProjectFilePath);
        Assert.Equal("/projects/existing.json", settings.Settings.LatestDbPath);
        Assert.Equal(1, settings.SaveCount);
    }

    [Fact]
    public async Task NewProjectDialogViewModel_OpenExistingCanceled_DoesNotCloseOrSave()
    {
        var settings = new FakeSettingsManager();
        var picker = new FakeFilePickerService();
        var vm = new NewProjectDialogViewModel(settings, picker);
        var closed = false;
        vm.CloseRequested += () => closed = true;

        await vm.OpenExistingCommand.ExecuteAsync(null);

        Assert.False(closed);
        Assert.True(vm.WasCanceled);
        Assert.Equal(0, settings.SaveCount);
    }

    [Fact]
    public async Task NewProjectDialogViewModel_CreateNew_SetsNewProjectFlagAndCloses()
    {
        var settings = new FakeSettingsManager();
        var picker = new FakeFilePickerService { SaveFileResult = "/projects/new.json" };
        var vm = new NewProjectDialogViewModel(settings, picker);
        var closed = false;
        vm.CloseRequested += () => closed = true;

        await vm.CreateNewCommand.ExecuteAsync(null);

        Assert.True(closed);
        Assert.False(vm.WasCanceled);
        Assert.True(vm.NewProject);
        Assert.Equal("/projects/new.json", vm.ProjectFilePath);
        Assert.Equal("/projects/new.json", settings.Settings.LatestDbPath);
        Assert.Equal(1, settings.SaveCount);
    }

    [Fact]
    public void NewProjectDialogViewModel_OpenLatest_ClosesOnlyWhenLatestPathExists()
    {
        var settings = new FakeSettingsManager();
        var vm = new NewProjectDialogViewModel(settings, new FakeFilePickerService());
        var closeCount = 0;
        vm.CloseRequested += () => closeCount++;

        vm.OpenLatestCommand.Execute(null);
        Assert.True(vm.WasCanceled);
        Assert.Equal(0, closeCount);

        settings.Settings.LatestDbPath = "/projects/latest.json";
        vm.OpenLatestCommand.Execute(null);
        Assert.False(vm.WasCanceled);
        Assert.Equal("/projects/latest.json", vm.ProjectFilePath);
        Assert.Equal(1, closeCount);
    }

    [Fact]
    public void PatchSelectViewModel_SaveAndDiscard_ManageSelectionAndRequestClose()
    {
        var p1 = new FileInfo("/tmp/patch1.bps");
        var p2 = new FileInfo("/tmp/patch2.bps");
        var vm = new PatchSelectViewModel([p1, p2]) { SelectedPatch = p1 };
        var closeCount = 0;
        vm.CloseRequested += () => closeCount++;

        vm.SaveCommand.Execute(null);
        Assert.Same(p1, vm.SelectedPatch);
        Assert.Equal(1, closeCount);

        vm.DiscardCommand.Execute(null);
        Assert.Null(vm.SelectedPatch);
        Assert.Equal(2, closeCount);
    }

    [Fact]
    public async Task RomSetGeneratorDialogViewModel_StartSuccess_SetsOutcomeAndCloses()
    {
        var context = new FakeDbContext();
        var dialogs = new FakeDialogService();
        var generator = new FakeRomSetGenerator
        {
            OnGenerateSet = (_, _) => Task.FromResult(new RomSetGeneratorResult { AddedRoms = 7, RemovedRoms = 3 })
        };
        var vm = new RomSetGeneratorDialogViewModel(context, generator, dialogs);
        var closed = false;
        vm.CloseRequested += () => closed = true;

        await vm.StartCommand.ExecuteAsync(null);

        Assert.True(closed);
        Assert.True(vm.FinishedSuccesfully);
        Assert.Equal(7, vm.Result.AddedRoms);
        Assert.Equal(3, vm.Result.RemovedRoms);
        Assert.Empty(dialogs.Errors);
    }

    [Fact]
    public async Task RomSetGeneratorDialogViewModel_StartFailure_ShowsErrorAndCloses()
    {
        var context = new FakeDbContext();
        var dialogs = new FakeDialogService();
        var generator = new FakeRomSetGenerator
        {
            OnGenerateSet = (_, _) => Task.FromException<RomSetGeneratorResult>(new InvalidOperationException("boom"))
        };
        var vm = new RomSetGeneratorDialogViewModel(context, generator, dialogs);
        var closed = false;
        vm.CloseRequested += () => closed = true;

        await vm.StartCommand.ExecuteAsync(null);

        Assert.True(closed);
        Assert.False(vm.FinishedSuccesfully);
        Assert.Single(dialogs.Errors);
        Assert.Equal("Rom Set Generation Failed", dialogs.Errors[0].Title);
    }

    [Fact]
    public async Task RomSetGeneratorDialogViewModel_Cancel_ClosesWhenIdle_AndCancelsWhenRunning()
    {
        var context = new FakeDbContext();
        var dialogs = new FakeDialogService();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var generator = new FakeRomSetGenerator
        {
            OnGenerateSet = async (_, ct) =>
            {
                started.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, ct);
                }
                catch (OperationCanceledException)
                {
                    canceled.TrySetResult();
                    throw;
                }
                return new RomSetGeneratorResult();
            }
        };

        var vm = new RomSetGeneratorDialogViewModel(context, generator, dialogs);
        var closeCount = 0;
        vm.CloseRequested += () => closeCount++;

        // Cancel before Start closes immediately
        await vm.CancelCommand.ExecuteAsync(null);
        Assert.Equal(1, closeCount);

        // Cancel while running triggers CancellationToken
        var testCt = TestContext.Current.CancellationToken;
        var startTask = vm.StartCommand.ExecuteAsync(null);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), testCt);

        await vm.CancelCommand.ExecuteAsync(null);
        await canceled.Task.WaitAsync(TimeSpan.FromSeconds(5), testCt);
        await startTask.WaitAsync(TimeSpan.FromSeconds(5), testCt);

        Assert.False(vm.FinishedSuccesfully);
        Assert.Equal(2, closeCount);
    }
}
