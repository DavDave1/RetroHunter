using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RetroHunter.Models;

namespace RetroHunter.Services;

public interface IRaClient
{
    Task<bool> TestLogin(string user, string apiKey);
    Task<RaUserProfile> GetUserProfile();
    Task<List<Game>> FetchGames(GameSystem gameSystem);
    Task UpdateGame(Game game, CancellationToken ct);
    Task<string> DownloadPatch(string patchUrl);
}