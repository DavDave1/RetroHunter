using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace RetroHunter.Services;

public class RetroHunterSettings
{
    public string LatestDbPath { get; set; } = "";

    #region RA Config

    public string RaName { get; set; } = string.Empty;

    public string RaApiKey { get; set; } = string.Empty;

    #endregion

    #region Tools config

    public string ChdmanExePath { get; set; } = string.Empty;

    public string DolphinToolExePath { get; set; } = string.Empty;

    #endregion
}

public interface ISettingsManager
{
    public RetroHunterSettings Settings { get; set; }
    public Task Load();
    public Task Save();
}

public class SettingsManager : ISettingsManager
{
    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };

    private readonly ILogger<SettingsManager>? _logger;
    private readonly string _settingsFilePath;

    public static string DefaultSettingsFilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RetroHunter",
            "settings.json");

    public SettingsManager(ILogger<SettingsManager>? logger)
        : this(logger, DefaultSettingsFilePath)
    {
    }

    public SettingsManager(ILogger<SettingsManager>? logger, string settingsFilePath)
    {
        if (string.IsNullOrWhiteSpace(settingsFilePath))
            throw new ArgumentException("Settings file path cannot be null or empty.", nameof(settingsFilePath));

        _logger = logger;
        _settingsFilePath = settingsFilePath;
    }

    public RetroHunterSettings Settings { get; set; } = new();

    public async Task Load()
    {
        try
        {
            if (File.Exists(_settingsFilePath))
            {
                using var stream = File.OpenRead(_settingsFilePath);
                Settings = await JsonSerializer.DeserializeAsync<RetroHunterSettings>(stream)
                               .ConfigureAwait(false) ?? new RetroHunterSettings();
            }
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Failed to read settings: {Message}", ex.Message);
            Settings = new RetroHunterSettings();
        }
    }

    public async Task Save()
    {
        string? tempFilePath = null;
        try
        {
            var directory = Path.GetDirectoryName(_settingsFilePath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                Directory.CreateDirectory(directory);

            tempFilePath = $"{_settingsFilePath}.{Guid.NewGuid():N}.tmp";
            await using (var stream = new FileStream(tempFilePath, FileMode.CreateNew, FileAccess.Write,
                             FileShare.None, 4096, useAsync: true))
            {
                await JsonSerializer.SerializeAsync(stream, Settings, SerializerOptions).ConfigureAwait(false);
                await stream.FlushAsync().ConfigureAwait(false);
            }

            File.Move(tempFilePath, _settingsFilePath, overwrite: true);
            tempFilePath = null;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Failed to write settings: {Message}", ex.Message);
            if (tempFilePath != null)
            {
                try
                {
                    File.Delete(tempFilePath);
                }
                catch
                {
                    // Ignore temp file cleanup failures.
                }
            }
        }
    }
}