using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using RetroHunter.Services;

namespace RetroHunter.Utils;

// From https://docs.avaloniaui.net/docs/guides/data-binding/how-to-bind-image-files
public static class ImageHelper
{
    private static readonly ImageLoader DefaultLoader = new(new HttpClient());

    public static Bitmap LoadFromResource(Uri resourceUri)
    {
        return DefaultLoader.LoadFromResource(resourceUri);
    }

    public static Task<Bitmap?> LoadFromWeb(Uri url, CancellationToken ct = default)
    {
        return DefaultLoader.LoadFromWeb(url, ct);
    }
}