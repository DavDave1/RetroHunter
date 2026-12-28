using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using Classic.CommonControls.Dialogs;
using RetroHunter.Persistence;
using RetroHunter.ViewModels;
using RetroHunter.Views;

namespace RetroHunter.Services;

public sealed class AvaloniaDialogService(
    IDbContext dbContext,
    IRaClient raClient,
    ISettingsManager settingsManager,
    IRomSetGenerator romSetGenerator,
    IFilePickerService filePickerService) : IDialogService
{
    public async Task ShowErrorAsync(string title, string message)
    {
        var owner = AvaloniaWindowProvider.GetMainWindow();
        if (owner == null)
            return;

        await MessageBox.ShowDialog(owner, message, title, MessageBoxButtons.Ok, MessageBoxIcon.Error);
    }

    public async Task ShowInfoAsync(string title, string message)
    {
        var owner = AvaloniaWindowProvider.GetMainWindow();
        if (owner == null)
            return;

        await MessageBox.ShowDialog(owner, message, title, MessageBoxButtons.Ok, MessageBoxIcon.Information);
    }

    public void CloseCurrentWindow()
    {
        AvaloniaWindowProvider.GetCurrentWindow()?.Close();
    }

    public async Task<NewProjectDialogResult> ShowNewProjectDialogAsync()
    {
        var vm = new NewProjectDialogViewModel(settingsManager, filePickerService);
        var dialog = new NewProjectDialog { DataContext = vm };
        var owner = AvaloniaWindowProvider.GetMainWindow();
        if (owner != null)
            await ShowModalAsync(dialog, vm, owner);

        return new NewProjectDialogResult(vm.WasCanceled, vm.ProjectFilePath, vm.NewProject);
    }

    public async Task<bool> ShowConfigureDialogAsync()
    {
        var vm = new ConfigureDialogViewModel(raClient, dbContext, settingsManager, this, filePickerService);
        var dialog = new ConfigureDialog { DataContext = vm };
        var owner = AvaloniaWindowProvider.GetCurrentWindow();
        if (owner != null)
            await ShowModalAsync(dialog, vm, owner);

        return !vm.WasCanceled;
    }

    public async Task<RomSetGeneratorDialogOutcome> ShowRomSetGeneratorDialogAsync()
    {
        var vm = new RomSetGeneratorDialogViewModel(dbContext, romSetGenerator, this);
        var dialog = new RomSetGeneratorProgressDialog { DataContext = vm };
        var owner = AvaloniaWindowProvider.GetCurrentWindow();
        if (owner != null)
            await ShowModalAsync(dialog, vm, owner);

        return new RomSetGeneratorDialogOutcome(vm.FinishedSuccesfully, vm.Result);
    }

    public async Task<FileInfo?> ShowPatchSelectDialogAsync(IEnumerable<FileInfo> patches)
    {
        var vm = new PatchSelectViewModel(patches);
        var dialog = new PatchSelectDialog { DataContext = vm };
        var owner = AvaloniaWindowProvider.GetMainWindow();
        if (owner != null)
            await ShowModalAsync(dialog, vm, owner);

        return vm.SelectedPatch;
    }

    private static async Task ShowModalAsync(Window dialog, IDialogCloseRequest vm, Window owner)
    {
        void OnCloseRequested()
        {
            if (Dispatcher.UIThread.CheckAccess())
                dialog.Close();
            else
                Dispatcher.UIThread.Post(dialog.Close);
        }

        vm.CloseRequested += OnCloseRequested;
        try
        {
            await dialog.ShowDialog(owner);
        }
        finally
        {
            vm.CloseRequested -= OnCloseRequested;
        }
    }
}
