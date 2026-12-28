using Avalonia.Media.Imaging;
using RetroHunter.Models;
using RetroHunter.Persistence;
using RetroHunter.Services;
using RetroHunter.ViewModels;

namespace RetroHunter.Tests.ViewModelsTests;

internal sealed class FakeSettingsManager : ISettingsManager
{
    public RetroHunterSettings Settings { get; set; } = new();
    public int LoadCount { get; private set; }
    public int SaveCount { get; private set; }

    public Task Load()
    {
        LoadCount++;
        return Task.CompletedTask;
    }

    public Task Save()
    {
        SaveCount++;
        return Task.CompletedTask;
    }
}

internal sealed class FakeDbContext : IDbContext
{
    public List<GameSystem> Systems { get; } = [];
    public UserConfig UserConfig { get; set; } = new();
    public string FilePath { get; set; } = string.Empty;

    public int LoadModelCallCount { get; private set; }
    public string? LastLoadedPath { get; private set; }
    public bool? LastLoadedIsNew { get; private set; }
    public int SaveChangesCallCount { get; private set; }
    public int ValidateRomsCallCount { get; private set; }
    public int MigrateCallCount { get; private set; }
    public int SyncGamesCallCount { get; private set; }
    public List<GameSystem> SyncedSystems { get; } = [];

    public Exception? LoadModelException { get; set; }
    public Exception? MigrateException { get; set; }

    public IEnumerable<GameSystem> GetSystems() => Systems;
    public IEnumerable<GameSystem> GetCheckedSystems() => Systems.Where(s => s.IsChecked);

    public Dictionary<string, Rom> GetRomsDictionary() =>
        Systems.SelectMany(s => s.Games).SelectMany(g => g.Roms)
            .ToDictionary(r => r.Hash, r => r);

    public Task LoadModelAsync(string modelFilePath, bool newProject)
    {
        LoadModelCallCount++;
        LastLoadedPath = modelFilePath;
        LastLoadedIsNew = newProject;
        if (LoadModelException != null)
            throw LoadModelException;
        FilePath = modelFilePath;
        return Task.CompletedTask;
    }

    public Task SaveChangesAsync()
    {
        SaveChangesCallCount++;
        return Task.CompletedTask;
    }

    public void SyncSystems(IEnumerable<GameSystem> raSystems)
    {
        Systems.Clear();
        Systems.AddRange(raSystems);
    }

    public void SyncGames(IEnumerable<Game> raGames, GameSystem system)
    {
        SyncGamesCallCount++;
        SyncedSystems.Add(system);
        system.Games.AddRange(raGames);
    }

    public bool ValidateRoms()
    {
        ValidateRomsCallCount++;
        return true;
    }

    public void MigrateDirStructure(DirStructureStyle oldStyle, DirStructureStyle newStyle)
    {
        MigrateCallCount++;
        if (MigrateException != null)
            throw MigrateException;
    }
}

internal sealed class FakeRaClient : IRaClient
{
    public bool LoginResult { get; set; } = true;
    public RaUserProfile UserProfileResult { get; set; } = new() { User = "TestUser", UserPic = "https://example.com/pic.png", TotalTruePoints = 1234 };
    public List<Game> FetchGamesResult { get; set; } = [];
    public string DownloadPatchResult { get; set; } = string.Empty;
    public Exception? FetchGamesException { get; set; }
    public Exception? UserProfileException { get; set; }
    public Func<Game, CancellationToken, Task>? OnUpdateGame { get; set; }

    public int TestLoginCallCount { get; private set; }
    public (string User, string ApiKey)? LastLoginArgs { get; private set; }
    public List<GameSystem> FetchedSystems { get; } = [];
    public List<string> DownloadedPatchUrls { get; } = [];

    public Task<bool> TestLogin(string user, string apiKey)
    {
        TestLoginCallCount++;
        LastLoginArgs = (user, apiKey);
        return Task.FromResult(LoginResult);
    }

    public Task<RaUserProfile> GetUserProfile()
    {
        if (UserProfileException != null)
            throw UserProfileException;
        return Task.FromResult(UserProfileResult);
    }

    public Task<List<Game>> FetchGames(GameSystem gameSystem)
    {
        FetchedSystems.Add(gameSystem);
        if (FetchGamesException != null)
            throw FetchGamesException;
        return Task.FromResult(FetchGamesResult);
    }

    public Task UpdateGame(Game game, CancellationToken ct) =>
        OnUpdateGame != null ? OnUpdateGame(game, ct) : Task.CompletedTask;

    public Task<string> DownloadPatch(string patchUrl)
    {
        DownloadedPatchUrls.Add(patchUrl);
        return Task.FromResult(DownloadPatchResult);
    }
}

internal sealed class FakeDialogService : IDialogService
{
    public List<(string Title, string Message)> Errors { get; } = [];
    public List<(string Title, string Message)> Infos { get; } = [];
    public int CloseCurrentWindowCallCount { get; private set; }
    public int ShowNewProjectCallCount { get; private set; }
    public int ShowConfigureCallCount { get; private set; }
    public int ShowRomSetGeneratorCallCount { get; private set; }
    public int ShowPatchSelectCallCount { get; private set; }

    public NewProjectDialogResult NewProjectResult { get; set; } = new(WasCanceled: true, string.Empty, false);
    public bool ConfigureResult { get; set; }
    public RomSetGeneratorDialogOutcome RomSetGeneratorOutcome { get; set; } = new(true, new RomSetGeneratorResult());
    public FileInfo? PatchSelectResult { get; set; }
    public IReadOnlyList<FileInfo>? LastOfferedPatches { get; private set; }

    public Task ShowErrorAsync(string title, string message)
    {
        Errors.Add((title, message));
        return Task.CompletedTask;
    }

    public Task ShowInfoAsync(string title, string message)
    {
        Infos.Add((title, message));
        return Task.CompletedTask;
    }

    public void CloseCurrentWindow() => CloseCurrentWindowCallCount++;

    public Task<NewProjectDialogResult> ShowNewProjectDialogAsync()
    {
        ShowNewProjectCallCount++;
        return Task.FromResult(NewProjectResult);
    }

    public Task<bool> ShowConfigureDialogAsync()
    {
        ShowConfigureCallCount++;
        return Task.FromResult(ConfigureResult);
    }

    public Task<RomSetGeneratorDialogOutcome> ShowRomSetGeneratorDialogAsync()
    {
        ShowRomSetGeneratorCallCount++;
        return Task.FromResult(RomSetGeneratorOutcome);
    }

    public Task<FileInfo?> ShowPatchSelectDialogAsync(IEnumerable<FileInfo> patches)
    {
        ShowPatchSelectCallCount++;
        var list = patches.ToList();
        LastOfferedPatches = list;
        return Task.FromResult(PatchSelectResult);
    }
}

internal sealed class FakeFilePickerService : IFilePickerService
{
    public Queue<string?> OpenFileResults { get; } = new();
    public string? SaveFileResult { get; set; }
    public string? OpenFolderResult { get; set; }

    public List<FileOpenOptions> OpenFileCalls { get; } = [];
    public List<FileSaveOptions> SaveFileCalls { get; } = [];
    public List<FolderOpenOptions> OpenFolderCalls { get; } = [];

    public Task<string?> OpenFileAsync(FileOpenOptions options)
    {
        OpenFileCalls.Add(options);
        return Task.FromResult(OpenFileResults.Count > 0 ? OpenFileResults.Dequeue() : null);
    }

    public Task<string?> SaveFileAsync(FileSaveOptions options)
    {
        SaveFileCalls.Add(options);
        return Task.FromResult(SaveFileResult);
    }

    public Task<string?> OpenFolderAsync(FolderOpenOptions options)
    {
        OpenFolderCalls.Add(options);
        return Task.FromResult(OpenFolderResult);
    }
}

internal sealed class FakeLauncherService : ILauncherService
{
    public List<DirectoryInfo> OpenedDirectories { get; } = [];
    public bool Result { get; set; } = true;

    public Task<bool> OpenDirectoryAsync(DirectoryInfo directory)
    {
        OpenedDirectories.Add(directory);
        return Task.FromResult(Result);
    }
}

internal sealed class FakeImageLoader : IImageLoader
{
    public List<Uri> ResourceRequests { get; } = [];
    public List<Uri> WebRequests { get; } = [];
    public Func<Uri, CancellationToken, Task<Bitmap?>>? OnLoadFromWeb { get; set; }

    public Bitmap LoadFromResource(Uri resourceUri)
    {
        ResourceRequests.Add(resourceUri);
        return null!;
    }

    public Task<Bitmap?> LoadFromWeb(Uri url, CancellationToken ct = default)
    {
        WebRequests.Add(url);
        return OnLoadFromWeb != null ? OnLoadFromWeb(url, ct) : Task.FromResult<Bitmap?>(null);
    }
}

internal sealed class FakeRomStorageService : IRomStorageService
{
    public HashSet<Rom> ExistingRoms { get; } = [];
    public Dictionary<RomFile, string> AbsolutePaths { get; } = [];
    public Func<Rom, long>? SizeResolver { get; set; }

    public string GetAbsolutePath(RomFile romFile) =>
        AbsolutePaths.TryGetValue(romFile, out var path) ? path : romFile.FilePath;

    public bool Exists(RomFile romFile) => File.Exists(GetAbsolutePath(romFile));
    public bool Exists(Rom rom) => ExistingRoms.Contains(rom);
    public bool HasValidRom(Game game) => game.Roms.Any(Exists);
    public long GetSize(RomFile romFile) => 0;
    public long GetSize(Rom rom) => SizeResolver?.Invoke(rom) ?? 0;
    public bool IsCompressed(RomFile romFile) => IsCompressed(romFile.FilePath);
    public bool IsCompressed(string filePath) => filePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
    public RomFileStream OpenStream(RomFile romFile) => new(GetAbsolutePath(romFile));
    public void Compress(RomFile romFile) { }
}

internal sealed class FakePatchService : IPatchService
{
    public List<Rom> PatchedRoms { get; } = [];
    public bool Result { get; set; } = true;

    public Task<bool> ApplyPatchAsync(Rom rom, IProgress<TaskProgressUpdate>? progress = null)
    {
        PatchedRoms.Add(rom);
        progress?.Report(new TaskProgressUpdate(Message: "Applying patch..."));
        return Task.FromResult(Result);
    }
}

internal sealed class FakeRomCompressionWorkflow : IRomCompressionWorkflow
{
    public List<Rom> CompressedRoms { get; } = [];
    public bool Result { get; set; } = true;

    public Task<bool> CompressRomAsync(Rom rom, IProgress<TaskProgressUpdate>? progress = null)
    {
        CompressedRoms.Add(rom);
        progress?.Report(new TaskProgressUpdate(Message: "Compressing...", Value: 50, Indeterminate: false));
        return Task.FromResult(Result);
    }
}

internal sealed class FakeRomSetGenerator : IRomSetGenerator
{
    public Func<IProgress<RomSetGeneratorProgress>, CancellationToken, Task<RomSetGeneratorResult>>? OnGenerateSet { get; set; }
    public List<(RomFile Src, Rom Target, string PatchFile)> PatchCalls { get; } = [];

    public Task<RomSetGeneratorResult> GenerateSet(IProgress<RomSetGeneratorProgress> progress, CancellationToken cancellationToken)
    {
        return OnGenerateSet != null
            ? OnGenerateSet(progress, cancellationToken)
            : Task.FromResult(new RomSetGeneratorResult());
    }

    public Task GenerateFromPatchAsync(RomFile srcRomFile, Rom targetRom, string patchFile)
    {
        PatchCalls.Add((srcRomFile, targetRom, patchFile));
        return Task.CompletedTask;
    }
}

internal sealed class FakeCompressService : ICompressService
{
    public int CompressCallCount { get; private set; }
    public Exception? ExceptionToThrow { get; set; }
    public float[] ProgressSteps { get; set; } = [50f, 100f];

    public Task CompressRom(UserConfig config, Rom rom, IProgress<CompressProgress>? progress = null)
    {
        CompressCallCount++;
        if (ExceptionToThrow != null)
            throw ExceptionToThrow;

        foreach (var step in ProgressSteps)
            progress?.Report(new CompressProgress { Percent = step });

        return Task.CompletedTask;
    }
}

internal sealed class FakeCompressServiceFactory(ICompressService service) : ICompressServiceFactory
{
    public int CreateCallCount { get; private set; }

    public ICompressService CreateCompressService(RetroHunterSettings settings, Rom rom)
    {
        CreateCallCount++;
        return service;
    }
}

internal sealed class FakeGameLibraryHost : IGameLibraryHost
{
    public IRomStorageService RomStorage { get; init; } = new FakeRomStorageService();
    public IImageLoader ImageLoader { get; init; } = new FakeImageLoader();
    public ILauncherService LauncherService { get; init; } = new FakeLauncherService();
    public IDialogService DialogService { get; init; } = new FakeDialogService();

    public List<Rom> PatchedRoms { get; } = [];
    public List<Rom> CompressedRoms { get; } = [];
    public int SaveChangesCallCount { get; private set; }
    public Action<Rom>? OnApplyPatch { get; set; }
    public Action<Rom>? OnCompressRom { get; set; }

    public Task ApplyPatchAsync(Rom rom)
    {
        PatchedRoms.Add(rom);
        OnApplyPatch?.Invoke(rom);
        return Task.CompletedTask;
    }

    public Task CompressRomAsync(Rom rom)
    {
        CompressedRoms.Add(rom);
        OnCompressRom?.Invoke(rom);
        return Task.CompletedTask;
    }

    public Task SaveChangesAsync()
    {
        SaveChangesCallCount++;
        return Task.CompletedTask;
    }
}
