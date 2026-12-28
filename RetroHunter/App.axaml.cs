using System.Net.Http;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RetroHunter.Persistence;
using RetroHunter.Services;
using RetroHunter.ViewModels;
using RetroHunter.Views;

namespace RetroHunter;

public class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // DI container
        var collection = new ServiceCollection();

        collection.AddLogging(builder => builder.AddConsole());

        collection.AddSingleton<SettingsManager>(sp => new SettingsManager(sp.GetService<ILogger<SettingsManager>>()));
        collection.AddSingleton<ISettingsManager>(sp => sp.GetRequiredService<SettingsManager>());
        collection.AddSingleton<IRomStorageService>(RomStorageService.Default);
        collection.AddSingleton<DbContext>(sp => new DbContext(
            romStorageService: sp.GetRequiredService<IRomStorageService>()));
        collection.AddSingleton<IDbContext>(sp => sp.GetRequiredService<DbContext>());
        collection.AddSingleton<HttpClient>();
        collection.AddSingleton<RaClient>(sp => new RaClient(
            sp.GetRequiredService<ISettingsManager>(),
            sp.GetRequiredService<HttpClient>()));
        collection.AddSingleton<IRaClient>(sp => sp.GetRequiredService<RaClient>());
        collection.AddSingleton<ImageLoader>(sp => new ImageLoader(
            sp.GetRequiredService<HttpClient>(),
            sp.GetService<ILogger<ImageLoader>>()));
        collection.AddSingleton<IImageLoader>(sp => sp.GetRequiredService<ImageLoader>());
        collection.AddSingleton<CompressServiceFactory>();
        collection.AddSingleton<ICompressServiceFactory>(sp => sp.GetRequiredService<CompressServiceFactory>());
        collection.AddSingleton<MatcherFactory>();

        collection.AddTransient<RomSetGenerator>();
        collection.AddTransient<IRomSetGenerator>(sp => sp.GetRequiredService<RomSetGenerator>());

        collection.AddSingleton<IFilePickerService, AvaloniaFilePickerService>();
        collection.AddSingleton<ILauncherService, AvaloniaLauncherService>();
        collection.AddSingleton<IDialogService, AvaloniaDialogService>();
        collection.AddTransient<IPatchService, PatchService>();
        collection.AddTransient<IRomCompressionWorkflow, RomCompressionWorkflow>();

        collection.AddTransient<MainViewModel>();
        collection.AddTransient<ConfigureDialogViewModel>();
        collection.AddTransient<NewProjectDialogViewModel>();
        collection.AddTransient<RomSetGeneratorDialogViewModel>();

        var services = collection.BuildServiceProvider();

        var settingsManager = services.GetRequiredService<ISettingsManager>();
        settingsManager.Load().GetAwaiter().GetResult();

        var vm = services.GetRequiredService<MainViewModel>();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow
            {
                DataContext = vm
            };
        else if (ApplicationLifetime is ISingleViewApplicationLifetime singleViewPlatform)
            singleViewPlatform.MainView = new MainView
            {
                DataContext = vm
            };

        base.OnFrameworkInitializationCompleted();
    }
}
