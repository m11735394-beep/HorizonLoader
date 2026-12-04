using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media.Imaging;

namespace HorizonLoader.Services;

public sealed class ImageCacheService
{
    private const long MaxCachedImageBytes = 25L * 1024L * 1024L;
    private const int MaxMemoryEntries = 96;
    private const long MaxMemoryBytes = 48L * 1024L * 1024L;

    private readonly HttpClient _httpClient;
    private readonly string _cacheDirectory;
    private readonly object _memoryCacheLock = new();
    private readonly Dictionary<string, MemoryCacheEntry> _memoryCache =
        new(StringComparer.Ordinal);
    private readonly LinkedList<string> _memoryCacheLru = new();
    private long _memoryCacheBytes;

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

    public Task<BitmapImage?> GetImageAsync(
        string url,
        int decodePixelWidth = 360,
        CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            return Task.FromResult<BitmapImage?>(null);

        decodePixelWidth = Math.Clamp(decodePixelWidth, 128, 1280);
        var memoryKey = CreateMemoryKey(uri.AbsoluteUri, decodePixelWidth);

        var cached = TryGetMemoryImage(memoryKey);
        if (cached is not null)
            return Task.FromResult<BitmapImage?>(cached);

        return LoadImageAsync(uri, memoryKey, decodePixelWidth, cancellationToken);
    }

    private async Task<BitmapImage?> LoadImageAsync(
        Uri uri,
        string memoryKey,
        int decodePixelWidth,
        CancellationToken cancellationToken)
    {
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
                }
            }

            await using var imageStream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                65536,
                true);

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = decodePixelWidth;
            image.StreamSource = imageStream;
            image.EndInit();
            image.Freeze();

            AddToMemoryCache(memoryKey, image);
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
                try
                {
                    if (File.Exists(temporaryPath))
                        File.Delete(temporaryPath);
                }
                catch
                {
                }
            }
        }
    }

    private static string CreateMemoryKey(string url, int decodePixelWidth) =>
        decodePixelWidth.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + url;

    private BitmapImage? TryGetMemoryImage(string key)
    {
        lock (_memoryCacheLock)
        {
            if (!_memoryCache.TryGetValue(key, out var entry))
                return null;

            _memoryCacheLru.Remove(entry.Node);
            entry.Node = _memoryCacheLru.AddFirst(key);
            return entry.Image;
        }
    }

    private void AddToMemoryCache(string key, BitmapImage image)
    {
        var estimatedBytes = EstimateImageBytes(image);

        lock (_memoryCacheLock)
        {
            if (_memoryCache.TryGetValue(key, out var existing))
            {
                _memoryCacheBytes -= existing.EstimatedBytes;
                _memoryCacheLru.Remove(existing.Node);
                _memoryCache.Remove(key);
            }

            var node = _memoryCacheLru.AddFirst(key);
            _memoryCache[key] = new MemoryCacheEntry(image, estimatedBytes, node);
            _memoryCacheBytes += estimatedBytes;

            while (_memoryCache.Count > MaxMemoryEntries ||
                   _memoryCacheBytes > MaxMemoryBytes)
            {
                var last = _memoryCacheLru.Last;
                if (last is null)
                    break;

                var removeKey = last.Value;
                _memoryCacheLru.RemoveLast();
                if (_memoryCache.Remove(removeKey, out var removed))
                    _memoryCacheBytes -= removed.EstimatedBytes;
            }
        }
    }

    private static long EstimateImageBytes(BitmapImage image)
    {
        try
        {
            var width = Math.Max(1, image.PixelWidth);
            var height = Math.Max(1, image.PixelHeight);
            return Math.Min(
                MaxMemoryBytes,
                checked((long)width * height * 4L));
        }
        catch
        {
            return 1;
        }
    }

    public Task ClearCacheAsync() => Task.Run(() =>
    {
        lock (_memoryCacheLock)
        {
            _memoryCache.Clear();
            _memoryCacheLru.Clear();
            _memoryCacheBytes = 0;
        }

        if (!Directory.Exists(_cacheDirectory))
            return;

        foreach (var file in Directory.EnumerateFiles(_cacheDirectory))
        {
            try
            {
                File.Delete(file);
            }
            catch
            {
            }
        }
    });

    private sealed class MemoryCacheEntry
    {
        public BitmapImage Image { get; }
        public long EstimatedBytes { get; }
        public LinkedListNode<string> Node { get; set; }

        public MemoryCacheEntry(
            BitmapImage image,
            long estimatedBytes,
            LinkedListNode<string> node)
        {
            Image = image;
            EstimatedBytes = estimatedBytes;
            Node = node;
        }
    }
}
