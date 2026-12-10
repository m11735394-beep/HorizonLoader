using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using HorizonLoader.Localization;
using HorizonLoader.Models;

namespace HorizonLoader.Services;

public sealed class CloudLanguageService
{
    private const string RepositoryRawRoot =
        "https://raw.githubusercontent.com/m11735394-beep/HorizonLoader/main/locales/";

    private const string CatalogUrl = RepositoryRawRoot + "index.json";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly HttpClient Client = CreateClient();

    public static string CacheDirectory => Path.Combine(AppConfig.AppDirectory, "locales");

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression =
                DecompressionMethods.GZip |
                DecompressionMethods.Deflate |
                DecompressionMethods.Brotli
        };

        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(25)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("HorizonLoader-CloudLanguages");
        client.DefaultRequestHeaders.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    public async Task<IReadOnlyList<CloudLanguageInfo>> GetCatalogAsync(
        CancellationToken cancellationToken = default)
    {
        await Task.Run(() => Directory.CreateDirectory(CacheDirectory), cancellationToken);
        var cachePath = Path.Combine(CacheDirectory, "index.json");

        try
        {
            using var response = await Client.GetAsync(
                CatalogUrl,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content
                .ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var catalog = await JsonSerializer.DeserializeAsync<CloudLanguageCatalog>(
                stream, JsonOptions, cancellationToken).ConfigureAwait(false);

            if (catalog?.Languages is null || catalog.Languages.Count < 60)
                throw new InvalidDataException("The cloud language index is incomplete.");

            var normalized = catalog.Languages
                .Where(language => IsSafeCode(language.Code) &&
                                   !string.IsNullOrWhiteSpace(language.NativeName) &&
                                   !string.IsNullOrWhiteSpace(language.EnglishName))
                .GroupBy(language => language.Code, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .OrderBy(language => language.EnglishName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (normalized.Count < 60)
                throw new InvalidDataException("The cloud language index contains fewer than 60 valid languages.");

            var normalizedCatalog = new CloudLanguageCatalog
            {
                Version = Math.Max(1, catalog.Version),
                Languages = normalized
            };
            await WriteJsonAtomicallyAsync(cachePath, normalizedCatalog, cancellationToken)
                .ConfigureAwait(false);
            return normalized;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch when (File.Exists(cachePath))
        {
            await using var cached = File.OpenRead(cachePath);
            var catalog = await JsonSerializer.DeserializeAsync<CloudLanguageCatalog>(
                cached, JsonOptions, cancellationToken).ConfigureAwait(false);
            if (catalog?.Languages is { Count: >= 60 })
                return catalog.Languages
                    .Where(language => IsSafeCode(language.Code))
                    .OrderBy(language => language.EnglishName, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            throw new InvalidDataException("The offline language index is invalid.");
        }
    }

    public async Task<CloudLanguagePackage> LoadCachedLanguageAsync(
        CloudLanguageInfo language,
        CancellationToken cancellationToken = default)
    {
        var cachePath = GetCachePath(language.Code);
        if (!File.Exists(cachePath))
            throw new FileNotFoundException("This language pack is not cached.", cachePath);

        await using var stream = File.OpenRead(cachePath);
        var package = await JsonSerializer.DeserializeAsync<CloudLanguagePackage>(
            stream, JsonOptions, cancellationToken).ConfigureAwait(false);

        ValidatePackage(language.Code, package);
        LocalizationService.RegisterCloudTranslations(
            language.Code,
            package!.Translations);
        return package;
    }

    public async Task<CloudLanguagePackage> DownloadLanguageAsync(
        CloudLanguageInfo language,
        CancellationToken cancellationToken = default,
        IProgress<double>? progress = null)
    {
        if (!IsSafeCode(language.Code))
            throw new InvalidDataException("The language code is invalid.");

        var relativeFile = string.IsNullOrWhiteSpace(language.File)
            ? language.Code + ".json"
            : language.File.Replace('\\', '/');

        if (relativeFile.StartsWith("/", StringComparison.Ordinal) ||
            relativeFile.Split('/').Any(part => part is "." or ".."))
        {
            throw new InvalidDataException("The language pack path is invalid.");
        }

        var url = RepositoryRawRoot + string.Join(
            "/",
            relativeFile.Split('/').Select(Uri.EscapeDataString));

        using var response = await Client.GetAsync(
            url,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var length = response.Content.Headers.ContentLength ?? 0;
        await using var source = await response.Content
            .ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var memory = new MemoryStream(length > 0 && length < 2_000_000 ? (int)length : 0);
        var buffer = new byte[32 * 1024];
        long total = 0;

        while (true)
        {
            var read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
                break;
            total += read;
            if (total > 2_000_000)
                throw new InvalidDataException("The language package is larger than the 2 MB safety limit.");
            await memory.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            if (length > 0)
                progress?.Report(Math.Clamp(total / (double)length, 0d, 1d));
        }

        memory.Position = 0;
        var package = await JsonSerializer.DeserializeAsync<CloudLanguagePackage>(
            memory, JsonOptions, cancellationToken).ConfigureAwait(false);
        ValidatePackage(language.Code, package);

        Directory.CreateDirectory(CacheDirectory);
        await WriteJsonAtomicallyAsync(
            GetCachePath(language.Code),
            package,
            cancellationToken).ConfigureAwait(false);

        LocalizationService.RegisterCloudTranslations(
            language.Code,
            package!.Translations);
        progress?.Report(1d);
        return package;
    }

    public bool IsLanguageCached(string code) =>
        IsSafeCode(code) && File.Exists(GetCachePath(code));

    public async Task CacheBuiltInLanguageAsync(
        CloudLanguageInfo language,
        IReadOnlyDictionary<string, string> translations,
        CancellationToken cancellationToken = default)
    {
        if (!IsSafeCode(language.Code) || translations.Count < 60)
            throw new InvalidDataException("The embedded language package is incomplete.");

        var package = new CloudLanguagePackage
        {
            Code = language.Code.ToLowerInvariant(),
            Translations = new Dictionary<string, string>(
                translations,
                StringComparer.OrdinalIgnoreCase)
        };

        Directory.CreateDirectory(CacheDirectory);
        await WriteJsonAtomicallyAsync(
            GetCachePath(language.Code),
            package,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> TryLoadCachedLanguageAsync(
        string code,
        CancellationToken cancellationToken = default)
    {
        if (!IsLanguageCached(code))
            return false;

        var language = new CloudLanguageInfo
        {
            Code = code,
            NativeName = code,
            EnglishName = code
        };
        await LoadCachedLanguageAsync(language, cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static string GetCachePath(string code)
    {
        if (!IsSafeCode(code))
            throw new InvalidDataException("The language code is invalid.");
        return Path.Combine(CacheDirectory, code.ToLowerInvariant() + ".json");
    }

    private static bool IsSafeCode(string? code) =>
        !string.IsNullOrWhiteSpace(code) &&
        code.Length <= 35 &&
        System.Text.RegularExpressions.Regex.IsMatch(
            code,
            "^[a-zA-Z]{2,3}(-[a-zA-Z0-9]{2,8})*$",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static void ValidatePackage(string expectedCode, CloudLanguagePackage? package)
    {
        if (package is null ||
            !string.Equals(package.Code, expectedCode, StringComparison.OrdinalIgnoreCase) ||
            package.Translations is null ||
            package.Translations.Count < 60)
        {
            throw new InvalidDataException($"The language pack for {expectedCode} is incomplete or invalid.");
        }
    }

    private static async Task WriteJsonAtomicallyAsync<T>(
        string path,
        T value,
        CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(path)
            ?? throw new InvalidOperationException("The language cache directory is invalid.");
        Directory.CreateDirectory(directory);
        var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            await using (var target = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                32 * 1024,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(
                    target,
                    value,
                    new JsonSerializerOptions
                    {
                        WriteIndented = true,
                        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
                    },
                    cancellationToken).ConfigureAwait(false);
                await target.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
            catch
            {
                // Temporary cache cleanup is best-effort.
            }
        }
    }
}

public sealed class CloudLanguageCatalog
{
    public int Version { get; set; } = 1;
    public List<CloudLanguageInfo> Languages { get; set; } = new();
}

public sealed class CloudLanguageInfo
{
    public string Code { get; set; } = string.Empty;
    public string NativeName { get; set; } = string.Empty;
    public string EnglishName { get; set; } = string.Empty;
    public string File { get; set; } = string.Empty;
    public bool Embedded { get; set; }
}

public sealed class CloudLanguagePackage
{
    public string Code { get; set; } = string.Empty;
    public Dictionary<string, string> Translations { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);
}
