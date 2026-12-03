using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media.Imaging;

namespace HorizonLoader.Services;

public sealed class ImageCacheService
{
    private readonly HttpClient _httpClient;
    private readonly string _cacheDirectory;

    public ImageCacheService(HttpClient httpClient, string cacheDirectory)
    {
        _httpClient = httpClient;
        if (_httpClient.DefaultRequestHeaders.UserAgent.Count == 0)
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("HorizonLoader/1.1");
        _cacheDirectory = cacheDirectory;
        Directory.CreateDirectory(_cacheDirectory);
    }

    public async Task<BitmapImage?> GetImageAsync(string url, int decodePixelWidth = 640, CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out _)) return null;
        decodePixelWidth = Math.Clamp(decodePixelWidth, 128, 1280);

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url))).ToLowerInvariant();
        var path = Path.Combine(_cacheDirectory, hash + ".img");

        try
        {
            if (!File.Exists(path))
            {
                await using var source = await _httpClient.GetStreamAsync(url, cancellationToken);
                var temp = path + ".tmp";
                await using (var destination = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true))
                    await source.CopyToAsync(destination, cancellationToken);
                File.Move(temp, path, true);
            }

            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = decodePixelWidth;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    public Task ClearCacheAsync() => Task.Run(() =>
    {
        if (!Directory.Exists(_cacheDirectory)) return;
        foreach (var file in Directory.EnumerateFiles(_cacheDirectory))
            try { File.Delete(file); } catch { }
    });
}
