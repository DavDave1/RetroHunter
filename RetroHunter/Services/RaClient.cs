using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using RetroHunter.Models;

namespace RetroHunter.Services;

public class RaClient : IRaClient
{
    private static readonly HttpClient SharedHttpClient = new();
    private static readonly JsonSerializerOptions JsonOptions = new();

    private readonly ISettingsManager _settingsManager;
    private readonly HttpClient _client;

    public RaClient(ISettingsManager settingsManager)
        : this(settingsManager, SharedHttpClient)
    {
    }

    public RaClient(ISettingsManager settingsManager, HttpClient httpClient)
    {
        _settingsManager = settingsManager ?? throw new ArgumentNullException(nameof(settingsManager));
        _client = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    }

    private string ApiKey => _settingsManager.Settings.RaApiKey;

    public async Task<bool> TestLogin(string user, string apiKey)
    {
        using var response = await _client.GetAsync(TestLoginUri(user, apiKey));
        return response.IsSuccessStatusCode;
    }

    public async Task<RaUserProfile> GetUserProfile()
    {
        using var response = await _client.GetAsync(GetUserProfileUri(_settingsManager.Settings.RaName));

        if (response.IsSuccessStatusCode)
        {
            await using var stream = await response.Content.ReadAsStreamAsync();
            var userProfile = await JsonSerializer.DeserializeAsync<RaUserProfile>(stream) ?? new RaUserProfile();
            userProfile.UserPic = $"{Constants.RA_BASE_URL}{userProfile.UserPic}";
            return userProfile;
        }

        throw new Exception(
            $"Failed to fetch profile for {_settingsManager.Settings.RaName}, server responded {response.StatusCode}");
    }

    public async Task<List<Game>> FetchGames(GameSystem gameSystem)
    {
        if (gameSystem.RaId == 0) throw new Exception($"Retroachievement ID for System {gameSystem.Name} is not valid");

        using var response = await _client.GetAsync(GetGamesUri(gameSystem.RaId));

        if (response.IsSuccessStatusCode)
        {
            await using var stream = await response.Content.ReadAsStreamAsync();
            var raGames = await JsonSerializer.DeserializeAsync<List<RaGame>>(stream) ?? [];
            return raGames.Select(g => g.ToGame()).ToList();
        }

        throw new Exception($"Failed to fetch games for {gameSystem.Name}, server responded {response.StatusCode}");
    }


    public async Task UpdateGame(Game game, CancellationToken ct)
    {
        var roms = await FetchGameRoms(game, ct);

        foreach (var raRom in roms)
        {
            var rom = game.Roms.FirstOrDefault(r => r.Hash == raRom.MD5);

            if (rom != null)
            {
                rom.RaName = raRom.Name;
                rom.PatchUrl = raRom.PatchUrl ?? "";
            }
        }
    }

    public async Task<string> DownloadPatch(string patchUrl)
    {
        var patchArchiveFileName = patchUrl.Substring(patchUrl.LastIndexOf('/') + 1);
        var patchArchiveFilePath = Path.Combine(Path.GetTempPath(), patchArchiveFileName);

        using var response = await _client.GetAsync(patchUrl, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        await using var s = await response.Content.ReadAsStreamAsync();
        await using var fs = new FileStream(patchArchiveFilePath, FileMode.Create);
        await s.CopyToAsync(fs);

        return patchArchiveFilePath;
    }

    private async Task<List<RaRom>> FetchGameRoms(Game game, CancellationToken ct)
    {
        if (game.RaId == 0) throw new Exception($"Retroachievement ID for Game {game.Name} is not valid");

        using var response = await _client.GetAsync(GetRomsUri(game.RaId), ct);

        if (response.IsSuccessStatusCode)
        {
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            var raRomsResponse = await JsonSerializer.DeserializeAsync<RaRomResponse>(stream, JsonOptions, ct);

            return raRomsResponse?.Results ?? [];
        }

        throw new Exception($"Rom fetching error for {game.Name}, served responded {response.StatusCode}");
    }

    private static string TestLoginUri(string user, string apiKey)
    {
        return $"{Constants.RA_BASE_URL}/API/API_GetUserProfile.php?u={Uri.EscapeDataString(user)}&y={Uri.EscapeDataString(apiKey)}";
    }

    private string GetUserProfileUri(string user)
    {
        return $"{Constants.RA_BASE_URL}/API/API_GetUserProfile.php?u={Uri.EscapeDataString(user)}&y={Uri.EscapeDataString(ApiKey)}";
    }

    private string GetSystemsUri()
    {
        return $"{Constants.RA_BASE_URL}/API/API_GetConsoleIDs.php?a=1&g=1&y={Uri.EscapeDataString(ApiKey)}";
    }

    private string GetGamesUri(int systemId)
    {
        return $"{Constants.RA_BASE_URL}/API/API_GetGameList.php?i={systemId}&f=1&h=1&y={Uri.EscapeDataString(ApiKey)}";
    }

    private string GetRomsUri(int gameId)
    {
        return $"{Constants.RA_BASE_URL}/API/API_GetGameHashes.php?i={gameId}&y={Uri.EscapeDataString(ApiKey)}";
    }
}

internal class RaGameSystem
{
    public int ID { get; set; }

    public string Name { get; set; } = string.Empty;

    public string IconUrl { get; set; } = string.Empty;

    public bool IsActive { get; set; }

    public bool IsGameSystem { get; set; }
}

internal class RaGame
{
    public int ID { get; set; }

    public string Title { get; set; } = string.Empty;

    public string ImageIcon { get; set; } = string.Empty;

    public int NumAchivements { get; set; }
    public int NumLeaderboards { get; set; }
    public int Points { get; set; }

    public List<string> Hashes { get; set; } = [];

    public Game ToGame()
    {
        var (gameTypes, gameName) = GameTypeAndNameFromString(Title);

        // detect subset
        if (gameTypes.Count == 0 && gameName.Contains("[Subset")) gameTypes.Add(GameType.Subset);

        return new Game
        {
            RaId = ID,
            IconUrl = $"{Constants.RA_BASE_URL}{ImageIcon}",
            GameTypes = gameTypes,
            Name = gameName,
            Roms = [.. Hashes.Select(h => new Rom { Hash = h.ToLower() })]
        };
    }

    private static (List<GameType>, string) GameTypeAndNameFromString(string str)
    {
        var trimmedStr = str;
        List<GameType> types = [];
        while (trimmedStr.StartsWith("~"))
            if (trimmedStr.StartsWith("~Homebrew~"))
            {
                types.Add(GameType.Homebrew);
                trimmedStr = trimmedStr.Remove(0, 10).Trim();
            }
            else if (trimmedStr.StartsWith("~Hack~"))
            {
                types.Add(GameType.Hack);
                trimmedStr = trimmedStr.Remove(0, 6).Trim();
            }
            else if (trimmedStr.StartsWith("~Unlicensed~"))
            {
                types.Add(GameType.Unlicensed);
                trimmedStr = trimmedStr.Remove(0, 12).Trim();
            }
            else if (trimmedStr.StartsWith("~Prototype~"))
            {
                types.Add(GameType.Prototype);
                trimmedStr = trimmedStr.Remove(0, 11).Trim();
            }
            else if (trimmedStr.StartsWith("~Demo~"))
            {
                types.Add(GameType.Demo);
                trimmedStr = trimmedStr.Remove(0, 6).Trim();
            }
            else if (trimmedStr.StartsWith("~Test Kit~"))
            {
                types.Add(GameType.TestKit);
                trimmedStr = trimmedStr.Remove(0, 10).Trim();
            }
            else
            {
                return (types, trimmedStr);
            }

        return (types, trimmedStr);
    }
}

public class RaUserProfile
{
    public string User { get; set; } = string.Empty;
    public string ULID { get; set; } = string.Empty;
    public string UserPic { get; set; } = string.Empty;
    public string MemberSince { get; set; } = string.Empty;
    public string RichPresenceMsg { get; set; } = string.Empty;
    public int LastGameID { get; set; }
    public int ContribCount { get; set; }
    public int ContribYield { get; set; }
    public int TotalPoints { get; set; }
    public int TotalSoftcorePoints { get; set; }
    public int TotalTruePoints { get; set; }
    public int Permissions { get; set; }
    public int Untracked { get; set; }
    public int ID { get; set; }
    public int UserWallActive { get; set; }
    public string Motto { get; set; } = string.Empty;
}

internal class RaRomResponse
{
    public List<RaRom> Results { get; set; } = [];
}

internal class RaRom
{
    private string _md5 = "";
    public string Name { get; set; } = string.Empty;

    public string MD5
    {
        get => _md5;
        set => _md5 = value.ToLower();
    }

    public List<string> Labels { get; set; } = [];

    public string? PatchUrl { get; set; }
}