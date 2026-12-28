using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;

namespace RetroHunter.Services;

public interface IImageLoader
{
    Bitmap LoadFromResource(Uri resourceUri);
    Task<Bitmap?> LoadFromWeb(Uri url, CancellationToken ct = default);
}