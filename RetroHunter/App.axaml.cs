using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Classic.CommonControls.Dialogs;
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
        collection.AddSingleton<DbContext>();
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
        collection.AddSingleton<MatcherFactory>();

        collection.AddTransient<RomSetGenerator>();

        collection.AddTransient<MainViewModel>();
        collection.AddTransient<ConfigureDialogViewModel>();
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

    public static Window CurrentWindow()
    {
        var desktop = Current!.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;

        return desktop!.Windows.FirstOrDefault(w => w.IsActive) ??
               desktop!.Windows.First(w => w != desktop!.MainWindow);
    }

    public static Window MainWindow()
    {
        var desktop = Current!.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
        return desktop!.MainWindow!;
    }

    public static async Task ShowError(string title, string description)
    {
        await MessageBox.ShowDialog(MainWindow(), description, title, MessageBoxButtons.Ok, MessageBoxIcon.Error);
    }

    public static async Task ShowInfo(string title, string description)
    {
        await MessageBox.ShowDialog(MainWindow(), description, title, MessageBoxButtons.Ok, MessageBoxIcon.Information);
    }
}