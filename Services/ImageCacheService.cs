using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media.Imaging;
using HorizonLoader.Models;

namespace HorizonLoader.Services;

public sealed class ImageCacheService
{
    private readonly HttpClient _httpClient;
    private readonly string _cacheDirectory;

    public ImageCacheService(HttpClient httpClient, string cacheDirectory)
    {
        _httpClient = httpClient;
        _cacheDirectory = cacheDirectory;
        Directory.CreateDirectory(_cacheDirectory);
    }

    public async Task<BitmapImage?> GetImageAsync(string url, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;

        var extension = ".img";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url))).ToLowerInvariant();
        var path = Path.Combine(_cacheDirectory, hash + extension);

        try
        {
            if (!File.Exists(path))
            {
                await using var source = await _httpClient.GetStreamAsync(url, cancellationToken);
                var temp = path + ".tmp";
                await using (var destination = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                    await source.CopyToAsync(destination, cancellationToken);
                File.Move(temp, path, true);
            }

            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
            using var memory = new MemoryStream();
            await stream.CopyToAsync(memory, cancellationToken);
            memory.Position = 0;

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = memory;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    public Task ClearCacheAsync()
    {
        return Task.Run(() =>
        {
            if (!Directory.Exists(_cacheDirectory)) return;
            foreach (var file in Directory.EnumerateFiles(_cacheDirectory))
            {
                try { File.Delete(file); } catch { }
            }
        });
    }
}
