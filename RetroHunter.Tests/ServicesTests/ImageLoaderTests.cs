using System.Net;
using Microsoft.Extensions.Logging;
using RetroHunter.Services;

namespace RetroHunter.Tests.ServicesTests;

public class ImageLoaderTests
{
    [Fact]
    public void Constructor_WithNullHttpClient_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new ImageLoader(null!));
    }

    [Fact]
    public void ImageLoader_ImplementsIImageLoader()
    {
        using var httpClient = new HttpClient(new FakeHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK))));
        var loader = new ImageLoader(httpClient);

        Assert.IsAssignableFrom<IImageLoader>(loader);
    }

    [Fact]
    public async Task LoadMethods_WithNullUri_ThrowArgumentNullException()
    {
        using var httpClient = new HttpClient(new FakeHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK))));
        IImageLoader loader = new ImageLoader(httpClient);

        Assert.Throws<ArgumentNullException>(() => loader.LoadFromResource(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            loader.LoadFromWeb(null!, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task LoadFromWeb_WhenHttpError_ReturnsNullLogsWarningAndDisposesResponse(HttpStatusCode statusCode)
    {
        var url = new Uri($"https://example.com/images/{(int)statusCode}.png");
        TrackingHttpResponseMessage? createdResponse = null;
        var logger = new RecordingLogger<ImageLoader>();

        var handler = new FakeHttpMessageHandler((_, _) =>
        {
            createdResponse = new TrackingHttpResponseMessage(statusCode);
            return Task.FromResult<HttpResponseMessage>(createdResponse);
        });
        using var httpClient = new HttpClient(handler);
        IImageLoader loader = new ImageLoader(httpClient, logger);

        var result = await loader.LoadFromWeb(url, TestContext.Current.CancellationToken);

        Assert.Null(result);
        Assert.NotNull(createdResponse);
        Assert.True(createdResponse.Disposed);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.IsType<HttpRequestException>(entry.Exception);
        Assert.Contains(url.ToString(), entry.Message);
    }

    [Fact]
    public async Task LoadFromWeb_WhenHttpErrorAndLoggerIsNull_ReturnsNullWithoutThrowing()
    {
        var url = new Uri("https://example.com/images/missing.png");
        TrackingHttpResponseMessage? createdResponse = null;

        var handler = new FakeHttpMessageHandler((_, _) =>
        {
            createdResponse = new TrackingHttpResponseMessage(HttpStatusCode.NotFound);
            return Task.FromResult<HttpResponseMessage>(createdResponse);
        });
        using var httpClient = new HttpClient(handler);
        IImageLoader loader = new ImageLoader(httpClient);

        var result = await loader.LoadFromWeb(url, TestContext.Current.CancellationToken);

        Assert.Null(result);
        Assert.NotNull(createdResponse);
        Assert.True(createdResponse.Disposed);
    }

    [Fact]
    public async Task LoadFromWeb_WhenHandlerThrowsHttpRequestException_ReturnsNullAndLogsWarning()
    {
        var url = new Uri("https://example.com/images/network-error.png");
        var logger = new RecordingLogger<ImageLoader>();
        var handler = new FakeHttpMessageHandler((_, _) =>
            throw new HttpRequestException("Network unreachable"));
        using var httpClient = new HttpClient(handler);
        IImageLoader loader = new ImageLoader(httpClient, logger);

        var result = await loader.LoadFromWeb(url, TestContext.Current.CancellationToken);

        Assert.Null(result);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.IsType<HttpRequestException>(entry.Exception);
        Assert.Contains(url.ToString(), entry.Message);
        Assert.Contains("Network unreachable", entry.Message);
    }

    [Fact]
    public async Task LoadFromWeb_WhenPreCancelled_PropagatesOperationCanceledExceptionWithoutLogging()
    {
        var url = new Uri("https://example.com/images/cancelled.png");
        var logger = new RecordingLogger<ImageLoader>();
        var handler = new FakeHttpMessageHandler((_, ct) =>
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        using var httpClient = new HttpClient(handler);
        IImageLoader loader = new ImageLoader(httpClient, logger);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => loader.LoadFromWeb(url, cts.Token));
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task LoadFromWeb_WhenCancelledInFlight_PropagatesOperationCanceledExceptionWithoutLogging()
    {
        var url = new Uri("https://example.com/images/in-flight.png");
        var logger = new RecordingLogger<ImageLoader>();
        using var cts = new CancellationTokenSource();

        var handler = new FakeHttpMessageHandler(async (_, ct) =>
        {
            cts.Cancel();
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var httpClient = new HttpClient(handler);
        IImageLoader loader = new ImageLoader(httpClient, logger);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => loader.LoadFromWeb(url, cts.Token));
        Assert.Empty(logger.Entries);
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

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<LogEntry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add(new LogEntry(logLevel, exception, formatter(state, exception)));
        }
    }

    private sealed record LogEntry(LogLevel Level, Exception? Exception, string Message);
}