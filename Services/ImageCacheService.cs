using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media.Imaging;

namespace HorizonLoader.Services;

public sealed class ImageCacheService
{
    private const long MaxCachedImageBytes = 25L * 1024L * 1024L;
    private readonly HttpClient _httpClient;
    private readonly string _cacheDirectory;

    public ImageCacheService(HttpClient httpClient, string cacheDirectory)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        if (_httpClient.DefaultRequestHeaders.UserAgent.Count == 0)
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("HorizonLoader/1.1");

        _cacheDirectory = string.IsNullOrWhiteSpace(cacheDirectory)
            ? throw new ArgumentException("An image cache directory is required.", nameof(cacheDirectory))
            : cacheDirectory;
        Directory.CreateDirectory(_cacheDirectory);
    }

    public async Task<BitmapImage?> GetImageAsync(
        string url,
        int decodePixelWidth = 640,
        CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            return null;

        decodePixelWidth = Math.Clamp(decodePixelWidth, 128, 1280);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri)))
            .ToLowerInvariant();
        var path = Path.Combine(_cacheDirectory, hash + ".img");
        string? temporaryPath = null;

        try
        {
            if (!File.Exists(path))
            {
                using var response = await _httpClient.GetAsync(
                    uri,
                    HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken);
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength is > MaxCachedImageBytes)
                    throw new InvalidDataException("The requested image exceeds the 25 MB cache limit.");

                await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
                temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                await using (var destination = new FileStream(
                    temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
                {
                    var buffer = new byte[65536];
                    long copied = 0;
                    int read;
                    while ((read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)) > 0)
                    {
                        copied += read;
                        if (copied > MaxCachedImageBytes)
                            throw new InvalidDataException("The requested image exceeds the 25 MB cache limit.");
                        await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    }
                    await destination.FlushAsync(cancellationToken);
                }

                try
                {
                    File.Move(temporaryPath, path, false);
                    temporaryPath = null;
                }
                catch (IOException) when (File.Exists(path))
                {
                    // Another request for the same URL completed the cache entry.
                    // Keep temporaryPath set so the finally block deletes our loser file.
                }
            }

            await using var imageStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = decodePixelWidth;
            image.StreamSource = imageStream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (temporaryPath is not null)
            {
                try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); }
                catch { }
            }
        }
    }

    public Task ClearCacheAsync() => Task.Run(() =>
    {
        if (!Directory.Exists(_cacheDirectory))
            return;

        foreach (var file in Directory.EnumerateFiles(_cacheDirectory))
        {
            try { File.Delete(file); }
            catch { }
        }
    });
}
