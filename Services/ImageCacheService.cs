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
    private const int MaxMemoryEntries = 60;
    private const long MaxMemoryBytes = 32L * 1024L * 1024L;

    private readonly HttpClient _httpClient;
    private readonly string _cacheDirectory;
    private readonly SemaphoreSlim _downloadSemaphore = new(4, 4);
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

        var hasDiskEntry = false;
        try
        {
            Directory.CreateDirectory(_cacheDirectory);
            if (!File.Exists(path))
            {
                await _downloadSemaphore.WaitAsync(cancellationToken);
                try
                {
                    // Requests for the same URL may arrive together while a virtualized
                    // row is being rebound. Recheck after acquiring a slot to avoid
                    // duplicate downloads of the same cache entry.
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
                }
                finally
                {
                    _downloadSemaphore.Release();
                }
            }

            hasDiskEntry = File.Exists(path);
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
            image.DecodePixelWidth = Math.Min(decodePixelWidth, 360);
            image.StreamSource = imageStream;
            image.EndInit();
            image.Freeze();

            AddToMemoryCache(memoryKey, image);
            return image;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch
        {
            // A corrupt on-disk image should not poison every later request.
            if (hasDiskEntry)
            {
                try { File.Delete(path); } catch { }
            }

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

    public Task<int> CleanupExpiredCacheFilesAsync(
        TimeSpan maxAge,
        CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            var cutoffUtc = DateTime.UtcNow - (maxAge <= TimeSpan.Zero ? TimeSpan.FromDays(14) : maxAge);
            var deleted = 0;
            try
            {
                if (!Directory.Exists(_cacheDirectory))
                    return 0;

                foreach (var file in Directory.EnumerateFiles(_cacheDirectory, "*", SearchOption.TopDirectoryOnly))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        var extension = Path.GetExtension(file);
                        var isTemporary = extension.Equals(".tmp", StringComparison.OrdinalIgnoreCase);
                        var isImageCache = extension.Equals(".img", StringComparison.OrdinalIgnoreCase);
                        if (!isTemporary && !isImageCache)
                            continue;

                        var info = new FileInfo(file);
                        var isBroken = isImageCache && info.Length == 0;
                        var isExpired = info.LastWriteTimeUtc < cutoffUtc;
                        // Do not delete in-flight download files; stale temporary
                        // files are cleaned together with expired/broken image entries.
                        if (isBroken || isExpired)
                        {
                            info.Delete();
                            deleted++;
                        }
                    }
                    catch (IOException)
                    {
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            return deleted;
        }, cancellationToken);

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
