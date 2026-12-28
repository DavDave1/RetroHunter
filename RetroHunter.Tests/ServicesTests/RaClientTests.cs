using System.Net;
using System.Text;
using System.Text.Json;
using RetroHunter.Models;
using RetroHunter.Services;

namespace RetroHunter.Tests.ServicesTests;

public class RaClientTests
{
    private static FakeSettingsManager CreateSettings(string user = "testuser", string apiKey = "testkey")
    {
        return new FakeSettingsManager(new RetroHunterSettings
        {
            RaName = user,
            RaApiKey = apiKey
        });
    }

    private static StringContent JsonContent(object payload)
    {
        var json = JsonSerializer.Serialize(payload);
        return new StringContent(json, Encoding.UTF8, "application/json");
    }

    [Fact]
    public void Constructor_WithNullArguments_ThrowsArgumentNullException()
    {
        using var httpClient = new HttpClient(new FakeHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK))));
        var settings = CreateSettings();

        Assert.Throws<ArgumentNullException>(() => new RaClient(null!));
        Assert.Throws<ArgumentNullException>(() => new RaClient(null!, httpClient));
        Assert.Throws<ArgumentNullException>(() => new RaClient(settings, null!));
    }

    [Fact]
    public void RaClient_ImplementsIRaClient()
    {
        using var httpClient = new HttpClient(new FakeHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK))));
        var client = new RaClient(CreateSettings(), httpClient);

        Assert.IsAssignableFrom<IRaClient>(client);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, true)]
    [InlineData(HttpStatusCode.Unauthorized, false)]
    [InlineData(HttpStatusCode.InternalServerError, false)]
    public async Task TestLogin_ReturnsExpectedResultAndDisposesResponse(HttpStatusCode statusCode, bool expected)
    {
        TrackingHttpResponseMessage? createdResponse = null;
        var handler = new FakeHttpMessageHandler((_, _) =>
        {
            createdResponse = new TrackingHttpResponseMessage(statusCode);
            return Task.FromResult<HttpResponseMessage>(createdResponse);
        });
        using var httpClient = new HttpClient(handler);
        IRaClient client = new RaClient(CreateSettings(), httpClient);

        var result = await client.TestLogin("alice", "key123");

        Assert.Equal(expected, result);
        Assert.NotNull(createdResponse);
        Assert.True(createdResponse.Disposed);
    }

    [Fact]
    public async Task TestLogin_EscapesUserAndApiKeyQueryParameters()
    {
        Uri? capturedUri = null;
        var handler = new FakeHttpMessageHandler((req, _) =>
        {
            capturedUri = req.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        using var httpClient = new HttpClient(handler);
        IRaClient client = new RaClient(CreateSettings(), httpClient);

        await client.TestLogin("user name&foo=1", "key+with/special#chars&x=2");

        Assert.NotNull(capturedUri);
        var expected =
            $"{Constants.RA_BASE_URL}/API/API_GetUserProfile.php" +
            $"?u={Uri.EscapeDataString("user name&foo=1")}" +
            $"&y={Uri.EscapeDataString("key+with/special#chars&x=2")}";
        Assert.Equal(expected, capturedUri.OriginalString);
    }

    [Fact]
    public async Task GetUserProfile_DeserializesProfilePrefixesUserPicAndEscapesQuery()
    {
        Uri? capturedUri = null;
        TrackingHttpResponseMessage? createdResponse = null;
        const string user = "Player One&Co";
        const string apiKey = "sec+ret=key#1";

        var handler = new FakeHttpMessageHandler((req, _) =>
        {
            capturedUri = req.RequestUri;
            createdResponse = new TrackingHttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    User = user,
                    UserPic = "/UserPic/PlayerOne.png",
                    TotalPoints = 4200,
                    Motto = "Retro!"
                }), Encoding.UTF8, "application/json")
            };
            return Task.FromResult<HttpResponseMessage>(createdResponse);
        });

        using var httpClient = new HttpClient(handler);
        IRaClient client = new RaClient(CreateSettings(user, apiKey), httpClient);

        var profile = await client.GetUserProfile();

        Assert.Equal(user, profile.User);
        Assert.Equal($"{Constants.RA_BASE_URL}/UserPic/PlayerOne.png", profile.UserPic);
        Assert.Equal(4200, profile.TotalPoints);
        Assert.Equal("Retro!", profile.Motto);

        Assert.NotNull(capturedUri);
        Assert.Equal(
            $"{Constants.RA_BASE_URL}/API/API_GetUserProfile.php?u={Uri.EscapeDataString(user)}&y={Uri.EscapeDataString(apiKey)}",
            capturedUri.OriginalString);
        Assert.NotNull(createdResponse);
        Assert.True(createdResponse.Disposed);
    }

    [Fact]
    public async Task GetUserProfile_WhenHttpError_ThrowsWithStatusCodeAndDisposesResponse()
    {
        TrackingHttpResponseMessage? createdResponse = null;
        var handler = new FakeHttpMessageHandler((_, _) =>
        {
            createdResponse = new TrackingHttpResponseMessage(HttpStatusCode.Unauthorized);
            return Task.FromResult<HttpResponseMessage>(createdResponse);
        });
        using var httpClient = new HttpClient(handler);
        IRaClient client = new RaClient(CreateSettings("alice", "bad"), httpClient);

        var ex = await Assert.ThrowsAsync<Exception>(() => client.GetUserProfile());

        Assert.Contains("alice", ex.Message);
        Assert.Contains(nameof(HttpStatusCode.Unauthorized), ex.Message);
        Assert.NotNull(createdResponse);
        Assert.True(createdResponse.Disposed);
    }

    [Fact]
    public async Task FetchGames_WithInvalidSystemRaId_Throws()
    {
        var handler = new FakeHttpMessageHandler((_, _) =>
            throw new InvalidOperationException("HTTP should not be called"));
        using var httpClient = new HttpClient(handler);
        IRaClient client = new RaClient(CreateSettings(), httpClient);

        var system = new GameSystem(); // RaId == 0

        await Assert.ThrowsAnyAsync<Exception>(() => client.FetchGames(system));
    }

    [Fact]
    public async Task FetchGames_ParsesAllTagsSubsetsHashesIconUrlsAndEscapesApiKey()
    {
        Uri? capturedUri = null;
        TrackingHttpResponseMessage? createdResponse = null;
        const string apiKey = "k&y+1=2";

        var payload = new[]
        {
            new
            {
                ID = 1,
                Title = "~Hack~ Super Hack World",
                ImageIcon = "/Images/1.png",
                Hashes = new[] { "AABBCC" }
            },
            new
            {
                ID = 2,
                Title = "~Homebrew~ Indie Quest",
                ImageIcon = "/Images/2.png",
                Hashes = new[] { "DDEEFF" }
            },
            new
            {
                ID = 3,
                Title = "~Unlicensed~ Bootleg Fighter",
                ImageIcon = "/Images/3.png",
                Hashes = new[] { "112233" }
            },
            new
            {
                ID = 4,
                Title = "~Prototype~ Early Build",
                ImageIcon = "/Images/4.png",
                Hashes = new[] { "445566" }
            },
            new
            {
                ID = 5,
                Title = "~Demo~ Preview Disc",
                ImageIcon = "/Images/5.png",
                Hashes = new[] { "778899" }
            },
            new
            {
                ID = 6,
                Title = "~Test Kit~ Dev ROM",
                ImageIcon = "/Images/6.png",
                Hashes = new[] { "AABB00" }
            },
            new
            {
                ID = 7,
                Title = "Chrono Trigger [Subset - Bonus]",
                ImageIcon = "/Images/7.png",
                Hashes = new[] { "CCDD00" }
            },
            new
            {
                ID = 8,
                Title = "~Hack~ ~Homebrew~ Hybrid Game",
                ImageIcon = "/Images/8.png",
                Hashes = new[] { "EEFF00" }
            },
            new
            {
                ID = 9,
                Title = "~Hack~ Tagged Game [Subset - Extra]",
                ImageIcon = "/Images/9.png",
                Hashes = new[] { "1234AB" }
            },
            new
            {
                ID = 10,
                Title = "~Other~ Mystery Title",
                ImageIcon = "/Images/10.png",
                Hashes = new[] { "9876CD" }
            },
            new
            {
                ID = 11,
                Title = "Plain Game",
                ImageIcon = "/Images/11.png",
                Hashes = new[] { "ABCDEF" }
            }
        };

        var handler = new FakeHttpMessageHandler((req, _) =>
        {
            capturedUri = req.RequestUri;
            createdResponse = new TrackingHttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };
            return Task.FromResult<HttpResponseMessage>(createdResponse);
        });

        using var httpClient = new HttpClient(handler);
        IRaClient client = new RaClient(CreateSettings(apiKey: apiKey), httpClient);
        var system = new GameSystem(GameSystemData.GameSystemType.SuperNintendo);

        var games = await client.FetchGames(system);

        Assert.NotNull(capturedUri);
        Assert.Equal(
            $"{Constants.RA_BASE_URL}/API/API_GetGameList.php?i={(int)GameSystemData.GameSystemType.SuperNintendo}&f=1&h=1&y={Uri.EscapeDataString(apiKey)}",
            capturedUri.OriginalString);
        Assert.NotNull(createdResponse);
        Assert.True(createdResponse.Disposed);

        Assert.Equal(11, games.Count);

        Assert.Equal([GameType.Hack], games[0].GameTypes);
        Assert.Equal("Super Hack World", games[0].Name);
        Assert.Equal($"{Constants.RA_BASE_URL}/Images/1.png", games[0].IconUrl);
        Assert.Equal("aabbcc", Assert.Single(games[0].Roms).Hash);

        Assert.Equal([GameType.Homebrew], games[1].GameTypes);
        Assert.Equal("Indie Quest", games[1].Name);

        Assert.Equal([GameType.Unlicensed], games[2].GameTypes);
        Assert.Equal("Bootleg Fighter", games[2].Name);

        Assert.Equal([GameType.Prototype], games[3].GameTypes);
        Assert.Equal("Early Build", games[3].Name);

        Assert.Equal([GameType.Demo], games[4].GameTypes);
        Assert.Equal("Preview Disc", games[4].Name);

        Assert.Equal([GameType.TestKit], games[5].GameTypes);
        Assert.Equal("Dev ROM", games[5].Name);

        Assert.Equal([GameType.Subset], games[6].GameTypes);
        Assert.Equal("Chrono Trigger [Subset - Bonus]", games[6].Name);

        Assert.Equal([GameType.Hack, GameType.Homebrew], games[7].GameTypes);
        Assert.Equal("Hybrid Game", games[7].Name);

        // Subset is only added when no prefix tags were matched.
        Assert.Equal([GameType.Hack], games[8].GameTypes);
        Assert.Equal("Tagged Game [Subset - Extra]", games[8].Name);

        // Unknown ~tag~ stops parsing and stays in the game name.
        Assert.Empty(games[9].GameTypes);
        Assert.Equal("~Other~ Mystery Title", games[9].Name);

        Assert.Empty(games[10].GameTypes);
        Assert.Equal("Plain Game", games[10].Name);
    }

    [Fact]
    public async Task FetchGames_WhenHttpError_ThrowsWithStatusCodeAndDisposesResponse()
    {
        TrackingHttpResponseMessage? createdResponse = null;
        var handler = new FakeHttpMessageHandler((_, _) =>
        {
            createdResponse = new TrackingHttpResponseMessage(HttpStatusCode.InternalServerError);
            return Task.FromResult<HttpResponseMessage>(createdResponse);
        });
        using var httpClient = new HttpClient(handler);
        IRaClient client = new RaClient(CreateSettings(), httpClient);
        var system = new GameSystem(GameSystemData.GameSystemType.Genesis);

        var ex = await Assert.ThrowsAsync<Exception>(() => client.FetchGames(system));

        Assert.Contains(system.Name, ex.Message);
        Assert.Contains(nameof(HttpStatusCode.InternalServerError), ex.Message);
        Assert.NotNull(createdResponse);
        Assert.True(createdResponse.Disposed);
    }

    [Fact]
    public async Task UpdateGame_UpdatesMatchingRomsEscapesApiKeyAndForwardsCancellation()
    {
        Uri? capturedUri = null;
        TrackingHttpResponseMessage? createdResponse = null;
        const string apiKey = "api&key=123+";

        var handler = new FakeHttpMessageHandler((req, ct) =>
        {
            ct.ThrowIfCancellationRequested();
            capturedUri = req.RequestUri;
            createdResponse = new TrackingHttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent(new
                {
                    Results = new[]
                    {
                        new { Name = "Game (USA).sfc", MD5 = "AABBCC", PatchUrl = (string?)"https://example.com/patch.zip" },
                        new { Name = "Game (Europe).sfc", MD5 = "DDEEFF", PatchUrl = (string?)null },
                        new { Name = "Unmatched.sfc", MD5 = "999999", PatchUrl = (string?)"https://example.com/other.zip" }
                    }
                })
            };
            return Task.FromResult<HttpResponseMessage>(createdResponse);
        });

        using var httpClient = new HttpClient(handler);
        IRaClient client = new RaClient(CreateSettings(apiKey: apiKey), httpClient);

        var game = new Game
        {
            RaId = 42,
            Name = "Game",
            Roms =
            [
                new Rom { Hash = "aabbcc" },
                new Rom { Hash = "ddeeff", PatchUrl = "old-url" },
                new Rom { Hash = "112233", RaName = "KeepMe" }
            ]
        };

        using var cts = new CancellationTokenSource();
        await client.UpdateGame(game, cts.Token);

        Assert.Equal("Game (USA).sfc", game.Roms[0].RaName);
        Assert.Equal("https://example.com/patch.zip", game.Roms[0].PatchUrl);
        Assert.Equal("Game (Europe).sfc", game.Roms[1].RaName);
        Assert.Equal("", game.Roms[1].PatchUrl);
        Assert.Equal("KeepMe", game.Roms[2].RaName);

        Assert.NotNull(capturedUri);
        Assert.Equal(
            $"{Constants.RA_BASE_URL}/API/API_GetGameHashes.php?i=42&y={Uri.EscapeDataString(apiKey)}",
            capturedUri.OriginalString);
        Assert.NotNull(createdResponse);
        Assert.True(createdResponse.Disposed);

        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.UpdateGame(game, cts.Token));
    }

    [Fact]
    public async Task UpdateGame_WithInvalidGameRaId_Throws()
    {
        var handler = new FakeHttpMessageHandler((_, _) =>
            throw new InvalidOperationException("HTTP should not be called"));
        using var httpClient = new HttpClient(handler);
        IRaClient client = new RaClient(CreateSettings(), httpClient);

        var game = new Game { RaId = 0, Name = "Invalid" };

        await Assert.ThrowsAsync<Exception>(() => client.UpdateGame(game, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task UpdateGame_WhenHttpError_ThrowsWithStatusCodeAndDisposesResponse()
    {
        TrackingHttpResponseMessage? createdResponse = null;
        var handler = new FakeHttpMessageHandler((_, _) =>
        {
            createdResponse = new TrackingHttpResponseMessage(HttpStatusCode.NotFound);
            return Task.FromResult<HttpResponseMessage>(createdResponse);
        });
        using var httpClient = new HttpClient(handler);
        IRaClient client = new RaClient(CreateSettings(), httpClient);

        var game = new Game { RaId = 99, Name = "Missing" };

        var ex = await Assert.ThrowsAsync<Exception>(() =>
            client.UpdateGame(game, TestContext.Current.CancellationToken));

        Assert.Contains("Missing", ex.Message);
        Assert.Contains(nameof(HttpStatusCode.NotFound), ex.Message);
        Assert.NotNull(createdResponse);
        Assert.True(createdResponse.Disposed);
    }

    [Fact]
    public async Task DownloadPatch_ReusesInjectedHttpClientWritesFileAndDisposesResponse()
    {
        var expectedBytes = Encoding.UTF8.GetBytes("patch-archive-bytes");
        var fileName = $"rh-test-patch-{Guid.NewGuid():N}.zip";
        var patchUrl = $"https://example.com/patches/{fileName}";
        Uri? capturedUri = null;
        TrackingHttpResponseMessage? createdResponse = null;

        var handler = new FakeHttpMessageHandler((req, _) =>
        {
            capturedUri = req.RequestUri;
            createdResponse = new TrackingHttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(expectedBytes)
            };
            return Task.FromResult<HttpResponseMessage>(createdResponse);
        });

        using var httpClient = new HttpClient(handler);
        IRaClient client = new RaClient(CreateSettings(), httpClient);

        string? downloadedPath = null;
        try
        {
            downloadedPath = await client.DownloadPatch(patchUrl);

            Assert.Equal(patchUrl, capturedUri?.OriginalString);
            Assert.Equal(Path.Combine(Path.GetTempPath(), fileName), downloadedPath);
            Assert.True(File.Exists(downloadedPath));
            Assert.Equal(expectedBytes, await File.ReadAllBytesAsync(downloadedPath, TestContext.Current.CancellationToken));
            Assert.NotNull(createdResponse);
            Assert.True(createdResponse.Disposed);
        }
        finally
        {
            if (downloadedPath != null && File.Exists(downloadedPath))
                File.Delete(downloadedPath);
        }
    }

    [Fact]
    public async Task DownloadPatch_WhenHttpError_ThrowsHttpRequestExceptionAndDisposesResponse()
    {
        var fileName = $"rh-test-patch-err-{Guid.NewGuid():N}.zip";
        var patchUrl = $"https://example.com/patches/{fileName}";
        var expectedPath = Path.Combine(Path.GetTempPath(), fileName);
        TrackingHttpResponseMessage? createdResponse = null;

        var handler = new FakeHttpMessageHandler((_, _) =>
        {
            createdResponse = new TrackingHttpResponseMessage(HttpStatusCode.BadGateway);
            return Task.FromResult<HttpResponseMessage>(createdResponse);
        });

        using var httpClient = new HttpClient(handler);
        IRaClient client = new RaClient(CreateSettings(), httpClient);

        await Assert.ThrowsAsync<HttpRequestException>(() => client.DownloadPatch(patchUrl));

        Assert.False(File.Exists(expectedPath));
        Assert.NotNull(createdResponse);
        Assert.True(createdResponse.Disposed);
    }

    private sealed class FakeSettingsManager(RetroHunterSettings settings) : ISettingsManager
    {
        public RetroHunterSettings Settings { get; set; } = settings;
        public Task Load() => Task.CompletedTask;
        public Task Save() => Task.CompletedTask;
    }

    private sealed class FakeHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return handler(request, cancellationToken);
        }
    }

    private sealed class TrackingHttpResponseMessage(HttpStatusCode statusCode) : HttpResponseMessage(statusCode)
    {
        public bool Disposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }
}