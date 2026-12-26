using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RetroHunter.Services;

namespace RetroHunter.Tests.ServicesTests;

public class SettingsManagerTests : IDisposable
{
    private readonly string _tempDir;

    public SettingsManagerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"RetroHunterSettingsTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    [Fact]
    public async Task SaveAndLoad_RoundTripsAllSettingsAndCreatesParentDirectory()
    {
        var settingsPath = Path.Combine(_tempDir, "nested", "config", "settings.json");
        var manager = new SettingsManager(null, settingsPath)
        {
            Settings = new RetroHunterSettings
            {
                LatestDbPath = "/roms/RetroHunter.json",
                RaName = "PlayerOne",
                RaApiKey = "secret-api-key-12345",
                ChdmanExePath = "/usr/bin/chdman",
                DolphinToolExePath = "/usr/bin/dolphin-tool"
            }
        };

        await manager.Save();

        Assert.True(File.Exists(settingsPath));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(settingsPath)!, "*.tmp"));

        var reloaded = new SettingsManager(null, settingsPath);
        await reloaded.Load();

        Assert.Equal("/roms/RetroHunter.json", reloaded.Settings.LatestDbPath);
        Assert.Equal("PlayerOne", reloaded.Settings.RaName);
        Assert.Equal("secret-api-key-12345", reloaded.Settings.RaApiKey);
        Assert.Equal("/usr/bin/chdman", reloaded.Settings.ChdmanExePath);
        Assert.Equal("/usr/bin/dolphin-tool", reloaded.Settings.DolphinToolExePath);
    }

    [Fact]
    public async Task Save_WhenPayloadShrinks_TruncatesCleanlyWithoutTrailingGarbage()
    {
        var settingsPath = Path.Combine(_tempDir, "settings.json");
        var manager = new SettingsManager(null, settingsPath)
        {
            Settings = new RetroHunterSettings
            {
                LatestDbPath = new string('a', 500),
                RaName = new string('b', 300),
                RaApiKey = new string('c', 300),
                ChdmanExePath = new string('d', 400),
                DolphinToolExePath = new string('e', 400)
            }
        };

        await manager.Save();
        var initialLength = new FileInfo(settingsPath).Length;

        manager.Settings = new RetroHunterSettings
        {
            LatestDbPath = "/db.json",
            RaName = "p1",
            RaApiKey = "k",
            ChdmanExePath = "",
            DolphinToolExePath = ""
        };

        await manager.Save();
        var shrunkLength = new FileInfo(settingsPath).Length;

        Assert.True(shrunkLength < initialLength);
        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));

        // Verify the raw file is strictly valid JSON with no trailing bytes.
        var rawJson = await File.ReadAllTextAsync(settingsPath, TestContext.Current.CancellationToken);
        var parsed = JsonSerializer.Deserialize<RetroHunterSettings>(rawJson);
        Assert.NotNull(parsed);
        Assert.Equal("/db.json", parsed.LatestDbPath);

        var reloaded = new SettingsManager(null, settingsPath);
        await reloaded.Load();

        Assert.Equal("/db.json", reloaded.Settings.LatestDbPath);
        Assert.Equal("p1", reloaded.Settings.RaName);
        Assert.Equal("k", reloaded.Settings.RaApiKey);
        Assert.Equal("", reloaded.Settings.ChdmanExePath);
        Assert.Equal("", reloaded.Settings.DolphinToolExePath);
    }

    [Fact]
    public async Task Load_WhenFileIsMissing_DoesNotThrowAndKeepsDefaults()
    {
        var settingsPath = Path.Combine(_tempDir, "missing.json");
        var manager = new SettingsManager(null, settingsPath);

        await manager.Load();

        Assert.NotNull(manager.Settings);
        Assert.Equal("", manager.Settings.LatestDbPath);
        Assert.Equal(string.Empty, manager.Settings.RaName);
        Assert.Equal(string.Empty, manager.Settings.RaApiKey);
        Assert.Equal(string.Empty, manager.Settings.ChdmanExePath);
        Assert.Equal(string.Empty, manager.Settings.DolphinToolExePath);
    }

    [Theory]
    [InlineData("{ not valid json")]
    [InlineData("")]
    [InlineData("null")]
    public async Task Load_WhenFileIsCorruptOrEmpty_DoesNotThrowAndFallsBackToDefaults(string content)
    {
        var settingsPath = Path.Combine(_tempDir, "settings.json");
        await File.WriteAllTextAsync(settingsPath, content, TestContext.Current.CancellationToken);

        var manager = new SettingsManager(null, settingsPath)
        {
            Settings = new RetroHunterSettings
            {
                RaName = "ExistingUser",
                LatestDbPath = "/existing.json"
            }
        };

        await manager.Load();

        Assert.NotNull(manager.Settings);
        Assert.Equal("", manager.Settings.LatestDbPath);
        Assert.Equal(string.Empty, manager.Settings.RaName);
        Assert.Equal(string.Empty, manager.Settings.RaApiKey);
        Assert.Equal(string.Empty, manager.Settings.ChdmanExePath);
        Assert.Equal(string.Empty, manager.Settings.DolphinToolExePath);
    }

    [Fact]
    public void ServiceCollection_ResolvesSameSingletonForInterfaceAndConcreteType()
    {
        var collection = new ServiceCollection();
        collection.AddLogging();
        collection.AddSingleton<SettingsManager>(sp =>
            new SettingsManager(sp.GetService<ILogger<SettingsManager>>()));
        collection.AddSingleton<ISettingsManager>(sp => sp.GetRequiredService<SettingsManager>());

        using var provider = collection.BuildServiceProvider();
        var byInterface = provider.GetRequiredService<ISettingsManager>();
        var byConcrete = provider.GetRequiredService<SettingsManager>();

        Assert.Same(byConcrete, byInterface);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_WithInvalidPath_ThrowsArgumentException(string invalidPath)
    {
        Assert.Throws<ArgumentException>(() => new SettingsManager(null, invalidPath));
    }
}
