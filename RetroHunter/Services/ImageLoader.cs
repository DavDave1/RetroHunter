using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Microsoft.Extensions.Logging;

namespace RetroHunter.Services;

public sealed class ImageLoader(HttpClient httpClient, ILogger<ImageLoader>? logger = null) : IImageLoader
{
    private readonly HttpClient _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    private readonly ConcurrentDictionary<Uri, Bitmap> _cache = new();

    public Bitmap LoadFromResource(Uri resourceUri)
    {
        ArgumentNullException.ThrowIfNull(resourceUri);

        return _cache.GetOrAdd(resourceUri, static uri =>
        {
            using var stream = AssetLoader.Open(uri);
            return new Bitmap(stream);
        });
    }

    public async Task<Bitmap?> LoadFromWeb(Uri url, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(url);

        if (_cache.TryGetValue(url, out var cached))
            return cached;

        try
        {
            using var response = await _httpClient.GetAsync(url, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var data = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            using var memoryStream = new MemoryStream(data);
            var bitmap = new Bitmap(memoryStream);
            var cachedBitmap = _cache.GetOrAdd(url, bitmap);
            if (!ReferenceEquals(cachedBitmap, bitmap))
                bitmap.Dispose();
            return cachedBitmap;
        }
        catch (HttpRequestException ex)
        {
            logger?.LogWarning(ex, "An error occurred while downloading image '{Url}' : {Message}", url, ex.Message);
            return null;
        }
    }
}