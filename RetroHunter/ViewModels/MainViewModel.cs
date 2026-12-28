using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RetroHunter.Models;
using RetroHunter.Persistence;
using RetroHunter.Services;

namespace RetroHunter.ViewModels;

public partial class MainViewModel : ViewModelBase, IGameLibraryHost, ITaskProgressTarget
{
    private readonly IPatchService _patchService = null!;
    private readonly IRomCompressionWorkflow _romCompressionWorkflow = null!;

    [ObservableProperty] public ObservableCollection<GameSystemCompanyViewModel> _companyList = [];

    protected IDbContext _dbContext = null!;

    [ObservableProperty] public GameViewModel? _detailGame;

    protected IDialogService _dialogService = null!;

    [ObservableProperty] private ObservableCollection<GameViewModel> _gamesList = [];

    [ObservableProperty] private bool _hasSelectedGame;

    protected IImageLoader _imageLoader = null!;

    protected ILauncherService _launcherService = null!;

    private CancellationTokenSource? _loadingDetailsCancellation;

    [ObservableProperty] private bool _progressIndeterminate;

    [ObservableProperty] private int _progressValue;

    protected IRaClient _raClient = null!;

    protected IRomStorageService _romStorageService = RomStorageService.Default;

    [ObservableProperty] private GameViewModel? _selectedGame;

    [ObservableProperty] private GameSystemViewModel? _selectedSystem;

    protected ISettingsManager _settingsManager = null!;

    [ObservableProperty] private string _statusMessage = string.Empty;

    [ObservableProperty] private Bitmap? _userIcon;

    [ObservableProperty] private RaUserProfile _userProfile = new();

    public MainViewModel(
        IDbContext dbContext,
        IRaClient raClient,
        ISettingsManager settingsManager,
        IRomStorageService romStorageService,
        IImageLoader imageLoader,
        IDialogService dialogService,
        ILauncherService launcherService,
        IPatchService patchService,
        IRomCompressionWorkflow romCompressionWorkflow)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _raClient = raClient ?? throw new ArgumentNullException(nameof(raClient));
        _settingsManager = settingsManager ?? throw new ArgumentNullException(nameof(settingsManager));
        _romStorageService = romStorageService ?? throw new ArgumentNullException(nameof(romStorageService));
        _imageLoader = imageLoader ?? throw new ArgumentNullException(nameof(imageLoader));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _launcherService = launcherService ?? throw new ArgumentNullException(nameof(launcherService));
        _patchService = patchService ?? throw new ArgumentNullException(nameof(patchService));
        _romCompressionWorkflow = romCompressionWorkflow ?? throw new ArgumentNullException(nameof(romCompressionWorkflow));

        UserIcon = TreeViewItemModel.GetCachedResourceBitmap("avares://RetroHunter/Assets/question.png", _imageLoader);

        var systems = _dbContext.GetSystems().ToList();
        var companyList = new ObservableCollection<GameSystemCompanyViewModel>();
        foreach (var company in Enum.GetValues<GameSystemCompany>())
            companyList.Add(new GameSystemCompanyViewModel(this, company,
                [.. systems.Where(gs => gs.Company == company).OrderBy(gs => gs.Name)]));
        CompanyList = companyList;
    }

    /// <summary>
    ///     Used for designer and progress helper unit tests.
    /// </summary>
    public MainViewModel()
    {
    }

    public IRomStorageService RomStorage => _romStorageService;
    public IImageLoader ImageLoader => _imageLoader;
    public ILauncherService LauncherService => _launcherService;
    public IDialogService DialogService => _dialogService;

    [RelayCommand]
    private async Task OpenDatabase()
    {
        try
        {
            var result = await _dialogService.ShowNewProjectDialogAsync();
            if (!result.WasCanceled)
            {
                await _dbContext.LoadModelAsync(result.ProjectFilePath, result.NewProject);
                await LoadModel();
            }
        }
        catch (Exception e)
        {
            await _dialogService.ShowErrorAsync("Failed to load project", e.Message);
        }
    }

    [RelayCommand]
    public async Task Configure()
    {
        var previousDirStyle = _dbContext.UserConfig.DirStructureStyle;
        var saved = await _dialogService.ShowConfigureDialogAsync();

        if (saved)
        {
            await _settingsManager.Save();

            if (previousDirStyle != _dbContext.UserConfig.DirStructureStyle)
                try
                {
                    _dbContext.MigrateDirStructure(previousDirStyle, _dbContext.UserConfig.DirStructureStyle);
                }
                catch (Exception e)
                {
                    _dbContext.UserConfig.DirStructureStyle = previousDirStyle;
                    await _dialogService.ShowErrorAsync("Failed to migrate ROM directories", e.Message);
                }

            _dbContext.ValidateRoms();
            await _dbContext.SaveChangesAsync();
        }

        await LoadModel();
    }

    [RelayCommand]
    public async Task FetchRaData()
    {
        using var progress = new ScopedTaskProgress(this, "Fetching systems...");

        try
        {
            var now = DateTime.UtcNow;
            var systems = _dbContext.GetSystems().Where(s => now.Subtract(s.LastUpdate).Days >= 7).ToList();
            progress.SetCount(systems.Count);

            foreach (var system in systems)
            {
                progress.SetMessage($"Fetching games for {system.Name}...");

                var fetchedGames = await _raClient.FetchGames(system);
                _dbContext.SyncGames(fetchedGames, system);
                await Task.Delay(500);
                progress.Step();
            }

            await _dbContext.SaveChangesAsync();
            await _dialogService.ShowInfoAsync("Data Fetching Successfull", "All sistems succesfully updated.");
        }
        catch (Exception e)
        {
            await _dialogService.ShowErrorAsync("Failed to fetch RetroAchievement data", e.Message);
        }

        await LoadModel();
    }

    [RelayCommand]
    public async Task GenerateSets()
    {
        var outcome = await _dialogService.ShowRomSetGeneratorDialogAsync();

        if (outcome.FinishedSuccessfully)
            await _dialogService.ShowInfoAsync("Rom Set Generation Complete",
                $"removed {outcome.Result.RemovedRoms} roms and added {outcome.Result.AddedRoms} roms");
        else
            await _dialogService.ShowErrorAsync("Rom Set Generation Finished with error",
                $"removed {outcome.Result.RemovedRoms} roms and added {outcome.Result.AddedRoms} roms");

        await _dbContext.SaveChangesAsync();
        await LoadModel();
    }

    [RelayCommand]
    public async Task FetchUserProfile()
    {
        if (_settingsManager.Settings.RaName == string.Empty) return;

        try
        {
            UserProfile = await _raClient.GetUserProfile();
            UserIcon = await _imageLoader.LoadFromWeb(new Uri(UserProfile.UserPic));
        }
        catch (Exception ex)
        {
            await _dialogService.ShowErrorAsync("Failed to update user profile", ex.Message);
        }
    }

    [RelayCommand]
    public async Task LoadModel()
    {
        if (Avalonia.Controls.Design.IsDesignMode)
            return;

        try
        {
            if (_dbContext.FilePath == string.Empty)
            {
                var result = await _dialogService.ShowNewProjectDialogAsync();
                if (!result.WasCanceled)
                {
                    await _dbContext.LoadModelAsync(result.ProjectFilePath, result.NewProject);
                }
                else
                {
                    _dialogService.CloseCurrentWindow();
                    return;
                }
            }

            var systems = _dbContext.GetSystems().ToList();
            foreach (var cvm in CompanyList)
                cvm.RefreshModel([.. systems.Where(gs => gs.Company == cvm.Company).OrderBy(gs => gs.Name)]);

            SelectedSystem = null;
            GamesList = [];

            await FetchUserProfile();
        }
        catch (Exception e)
        {
            await _dialogService.ShowErrorAsync("Failed to load project", e.Message);
        }
    }

    [RelayCommand]
    public Task ShowReport() => Task.CompletedTask;

    public async Task ApplyPatchAsync(Rom rom)
    {
        using var progress = new ScopedTaskProgress(this, "Downloading patch file...");
        await _patchService.ApplyPatchAsync(rom, progress);
    }

    public async Task CompressRomAsync(Rom rom)
    {
        using var progress = new ScopedTaskProgress(this, $"Compressing {rom.RaName}", 100);
        await _romCompressionWorkflow.CompressRomAsync(rom, progress);
    }

    public virtual async Task SaveChangesAsync()
    {
        await _dbContext.SaveChangesAsync();
    }

    public virtual async Task UpdateGameData(Game game, CancellationToken token)
    {
        await _raClient.UpdateGame(game, token);
    }

    partial void OnSelectedSystemChanged(GameSystemViewModel? value)
    {
        GamesList = value?.Games ?? [];
    }

    partial void OnSelectedGameChanged(GameViewModel? value)
    {
        var previousCts = Interlocked.Exchange(ref _loadingDetailsCancellation, null);
        previousCts?.Cancel();

        HasSelectedGame = value != null;

        if (value == null)
        {
            DetailGame = null;
            return;
        }

        var cts = new CancellationTokenSource();
        _loadingDetailsCancellation = cts;

        _ = LoadDetailsAsync(value, cts);
    }

    private async Task LoadDetailsAsync(GameViewModel selectedGame, CancellationTokenSource cts)
    {
        var token = cts.Token;
        try
        {
            await Task.Run(async () =>
            {
                token.ThrowIfCancellationRequested();
                await UpdateGameData(selectedGame.Game, token);
                token.ThrowIfCancellationRequested();
                await selectedGame.LoadDetails(token);
            }, token);

            if (!token.IsCancellationRequested)
                await TreeViewItemModel.RunOnUIThreadAsync(() =>
                {
                    if (!token.IsCancellationRequested)
                        DetailGame = selectedGame;
                });
        }
        catch (OperationCanceledException)
        {
            // Selection changed while loading details; ignore.
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to load details for {selectedGame.Game.Name}: {ex}");
        }
        finally
        {
            Interlocked.CompareExchange(ref _loadingDetailsCancellation, null, cts);
            cts.Dispose();
        }
    }
}

public class ScopedTaskProgress : IDisposable, IProgress<CompressProgress>, IProgress<TaskProgressUpdate>
{
    private readonly ITaskProgressTarget _target;
    private int _count;
    private double _progress;
    private double _step;

    public ScopedTaskProgress(ITaskProgressTarget target, string message, int count = 0)
    {
        _target = target;
        SetCount(count);
        SetMessage(message);
    }

    public void Dispose()
    {
        TreeViewItemModel.RunOnUIThread(() =>
        {
            _target.StatusMessage = "";
            _target.ProgressValue = 0;
            _target.ProgressIndeterminate = false;
        });
    }

    public void Report(CompressProgress value)
    {
        _progress = value.Percent;
        var progressValue = (int)_progress;
        TreeViewItemModel.RunOnUIThread(() => _target.ProgressValue = progressValue);
    }

    public void Report(TaskProgressUpdate value)
    {
        if (value.Value.HasValue)
            _progress = value.Value.Value;

        TreeViewItemModel.RunOnUIThread(() =>
        {
            if (value.Message != null)
                _target.StatusMessage = value.Message;
            if (value.Indeterminate.HasValue)
                _target.ProgressIndeterminate = value.Indeterminate.Value;
            if (value.Value.HasValue)
                _target.ProgressValue = value.Value.Value;
        });
    }

    public void SetCount(int count)
    {
        _count = count;
        _step = count > 0 ? 100.0 / count : 0;
        _progress = 0;
        TreeViewItemModel.RunOnUIThread(() =>
        {
            _target.ProgressIndeterminate = count <= 0;
            _target.ProgressValue = 0;
        });
    }

    public void Step()
    {
        _progress += _step;
        var progressValue = (int)_progress;
        TreeViewItemModel.RunOnUIThread(() => _target.ProgressValue = progressValue);
    }

    public void SetMessage(string message)
    {
        TreeViewItemModel.RunOnUIThread(() => _target.StatusMessage = message);
    }
}
