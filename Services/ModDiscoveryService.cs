using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using HorizonLoader.Models;

namespace HorizonLoader.Services;

public sealed class ModDiscoveryService
{
    private static readonly string[] GodotKeywords =
    [
        "Godot 4.8",
        "Godot 4",
        "new-test",
        "mod.json",
        "main.gd",
        ".pck",
        ".gdextension",
        "the-long-drive-godot",
        "tld-2026"
    ];
    private static readonly string[] UnityKeywords =
    [
        "BepInEx",
        "UnityEngine",
        "Unity 2024",
        "Unity 2023",
        "TLDLoader"
    ];
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(8)
        };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("HorizonLoader", "2.0.0"));
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public async Task<IReadOnlyList<ModItem>> SearchGitHubAsync(
        string query,
        CancellationToken cancellationToken = default)
    {
        var safeQuery = string.IsNullOrWhiteSpace(query) ? "the-long-drive" : query.Trim();
        var dateQuery = "pushed:>2026-01-01";
        var topics = "(topic:the-long-drive OR topic:tld-mod OR topic:the-long-drive-godot OR topic:tld-2026)";
        var githubQuery = $"{safeQuery} {topics} {dateQuery}";

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));

        var url = "https://api.github.com/search/repositories?per_page=20&sort=updated&order=desc&q=" +
                  Uri.EscapeDataString(githubQuery);

        using var response = await Http.GetAsync(url, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false));

        if (!document.RootElement.TryGetProperty("items", out var items) ||
            items.ValueKind != JsonValueKind.Array)
            return Array.Empty<ModItem>();

        var result = new List<ModItem>();
        foreach (var item in items.EnumerateArray())
        {
            timeout.Token.ThrowIfCancellationRequested();

            var fullName = GetString(item, "full_name");
            if (string.IsNullOrWhiteSpace(fullName))
                continue;

            var htmlUrl = GetString(item, "html_url") ?? string.Empty;
            var defaultBranch = GetString(item, "default_branch") ?? "main";
            var readme = await GetTextSafeAsync(
                $"https://raw.githubusercontent.com/{fullName}/{defaultBranch}/README.md",
                timeout.Token).ConfigureAwait(false);
            var releases = await GetTextSafeAsync(
                $"https://api.github.com/repos/{fullName}/releases?per_page=5",
                timeout.Token).ConfigureAwait(false);

            var metadata = string.Join("\n", new[]
            {
                GetString(item, "description"),
                fullName,
                readme,
                releases
            }.Where(value => !string.IsNullOrWhiteSpace(value)));

            var engine = DetectEngine(metadata);
            var tags = BuildCompatibilityTags(metadata, engine);

            result.Add(new ModItem
            {
                Id = "github:" + fullName,
                Name = GetString(item, "name") ?? fullName,
                Version = ExtractLatestReleaseVersion(releases) ?? "latest",
                Author = fullName.Split('/')[0],
                Description = GetString(item, "description") ?? "Community GitHub repository.",
                Category = "Live Discovery",
                DownloadUrl = htmlUrl,
                SourceUrl = htmlUrl,
                SupportedGameVersion = engine == "godot2026"
                    ? GameEngineInfo.Godot2026Build
                    : engine == "unity_legacy"
                        ? GameEngineInfo.UnityLegacyBuild
                        : engine == "unity_beta"
                            ? GameEngineInfo.UnityBetaBuild
                            : "Unverified",
                Compatibility = string.Join(", ", tags),
                IsLiveDiscovery = true,
                IsFreshRelease = true,
                LastUpdated = ParseDate(GetString(item, "pushed_at")),
                Stars = GetInt(item, "stargazers_count"),
                Engine = engine,
                CompatibilityTags = tags.ToList(),
                InstallationInstructions = engine == "godot2026"
                    ? "Godot 4.8/new-test: verify the package contains mod.json + main.gd or a PCK/GDExtension payload, then install it under <GameRoot>\\Mods."
                    : engine == "unity_legacy"
                        ? "Unity 2023 Legacy: install through the BepInEx/TLDLoader Unity path."
                        : engine == "unity_beta"
                            ? "Unity 2024 beta: install through the BepInEx 5 / HorizonLoader Unity path."
                            : "Engine could not be verified from the live repository metadata."
            });
        }

        if (result.Count == 0)
        {
            var fallbackQuery = $"{safeQuery} {topics} pushed:>2025-12-01";
            var fallbackUrl = "https://api.github.com/search/repositories?per_page=20&sort=updated&order=desc&q=" + Uri.EscapeDataString(fallbackQuery);
            using var fallbackResponse = await Http.GetAsync(fallbackUrl, timeout.Token).ConfigureAwait(false);
            if (fallbackResponse.IsSuccessStatusCode)
            {
                using var fallbackDocument = JsonDocument.Parse(await fallbackResponse.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false));
                if (fallbackDocument.RootElement.TryGetProperty("items", out var fallbackItems) && fallbackItems.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in fallbackItems.EnumerateArray())
                    {
                        var fullName = GetString(item, "full_name");
                        if (string.IsNullOrWhiteSpace(fullName)) continue;
                        result.Add(new ModItem
                        {
                            Id = "github:" + fullName,
                            Name = GetString(item, "name") ?? fullName,
                            Version = "latest",
                            Author = fullName.Split('/')[0],
                            Description = GetString(item, "description") ?? "Community GitHub repository.",
                            Category = "Live Discovery",
                            DownloadUrl = GetString(item, "html_url") ?? string.Empty,
                            SourceUrl = GetString(item, "html_url") ?? string.Empty,
                            SupportedGameVersion = "Unverified",
                            Compatibility = "Unverified",
                            IsLiveDiscovery = true,
                            IsFreshRelease = false,
                            LastUpdated = ParseDate(GetString(item, "pushed_at")),
                            Stars = GetInt(item, "stargazers_count"),
                            Engine = "unknown",
                            CompatibilityTags = new List<string> { "Unverified" },
                            InstallationInstructions = "Engine could not be verified from the live repository metadata."
                        });
                    }
                }
            }
        }

        return result;
    }

    public async Task<IReadOnlyList<ModItem>> SearchNexusModsAsync(
        string query,
        CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));

        var searchUrl =
            "https://www.nexusmods.com/thelongdrive/search?keyword=" +
            Uri.EscapeDataString(string.IsNullOrWhiteSpace(query) ? "godot 2026" : query.Trim());

        var html = await GetTextSafeAsync(searchUrl, timeout.Token).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(html))
            return Array.Empty<ModItem>();

        var ids = Regex.Matches(
                html,
                @"/thelongdrive/mods/(?<id>\d+)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Select(match => match.Groups["id"].Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .ToList();

        var result = new List<ModItem>();
        foreach (var id in ids)
        {
            timeout.Token.ThrowIfCancellationRequested();

            var pageUrl = $"https://www.nexusmods.com/thelongdrive/mods/{id}";
            var page = await GetTextSafeAsync(pageUrl, timeout.Token).ConfigureAwait(false);
            var title = ExtractHtmlTitle(page) ?? $"Nexus Mod {id}";
            var description = ExtractMetaDescription(page) ?? "Nexus Mods community entry.";
            var metadata = title + "\n" + description + "\n" + page;

            var engine = DetectEngine(metadata);
            var tags = BuildCompatibilityTags(metadata, engine);

            result.Add(new ModItem
            {
                Id = "nexus:" + id,
                Name = title,
                Version = "latest",
                Author = "Nexus Mods",
                Description = description,
                Category = "Live Discovery",
                SourceUrl = pageUrl,
                DownloadUrl = string.Empty,
                SupportedGameVersion = engine == "godot2026"
                    ? GameEngineInfo.Godot2026Build
                    : engine == "unity_legacy"
                        ? GameEngineInfo.UnityLegacyBuild
                        : GameEngineInfo.UnityBetaBuild,
                Compatibility = string.Join(", ", tags),
                IsLiveDiscovery = true,
                Engine = engine,
                CompatibilityTags = tags.ToList(),
                InstallationInstructions = "Open the Nexus Mods page and verify the engine badge before downloading."
            });
        }

        return result;
    }

    public async Task<IReadOnlyList<ModItem>> SearchCustomRepositoryAsync(
        string feedUrl,
        CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(feedUrl?.Trim(), UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps)
            throw new ArgumentException("Custom mod repositories must use HTTPS.", nameof(feedUrl));

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));

        var json = await GetTextSafeAsync(uri.ToString(), timeout.Token).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json))
            return Array.Empty<ModItem>();

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        JsonElement array;

        if (root.ValueKind == JsonValueKind.Array)
            array = root;
        else if (root.TryGetProperty("mods", out var mods) && mods.ValueKind == JsonValueKind.Array)
            array = mods;
        else
            return Array.Empty<ModItem>();

        var result = new List<ModItem>();
        foreach (var element in array.EnumerateArray())
        {
            try
            {
                var mod = JsonSerializer.Deserialize<ModItem>(element.GetRawText(), new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
                if (mod is null)
                    continue;

                mod.Engine = string.IsNullOrWhiteSpace(mod.Engine)
                    ? DetectEngine($"{mod.Name} {mod.Description} {mod.Compatibility}")
                    : mod.Engine;
                if (mod.CompatibilityTags.Count == 0)
                    mod.CompatibilityTags = BuildCompatibilityTags(
                        $"{mod.Name} {mod.Description} {mod.Compatibility}",
                        mod.Engine).ToList();
                mod.IsLiveDiscovery = true;
                result.Add(mod);
            }
            catch
            {
            }
        }

        return result;
    }

    private static async Task<string> GetTextSafeAsync(string url, CancellationToken ct)
    {
        try
        {
            using var response = await Http.GetAsync(url, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return string.Empty;
            return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string DetectEngine(string text)
    {
        var value = text ?? string.Empty;

        var hasScriptGodot =
            value.Contains("mod.json", StringComparison.OrdinalIgnoreCase) &&
            value.Contains("main.gd", StringComparison.OrdinalIgnoreCase);
        var hasStrongGodot =
            hasScriptGodot ||
            value.Contains("Godot 4.8", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("new-test", StringComparison.OrdinalIgnoreCase) ||
            value.Contains(".pck", StringComparison.OrdinalIgnoreCase) ||
            value.Contains(".gdextension", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("GDScript", StringComparison.OrdinalIgnoreCase);

        var hasUnity =
            UnityKeywords.Any(keyword => value.Contains(keyword, StringComparison.OrdinalIgnoreCase));

        if (hasStrongGodot && !hasUnity)
            return "godot2026";

        if (hasUnity && !hasStrongGodot)
            return value.Contains("2023", StringComparison.OrdinalIgnoreCase)
                ? "unity_legacy"
                : "unity_beta";

        if (hasStrongGodot && hasUnity)
        {
            // Mixed pages are treated as unverified until the actual archive payload is inspected.
            return "unknown";
        }

        return "unknown";
    }

    private static IReadOnlyList<string> BuildCompatibilityTags(string text, string engine)
    {
        var tags = new List<string>();
        if (engine == "godot2026")
        {
            tags.Add("Godot 4");
            tags.Add("2026");
            if (text.Contains("new-test", StringComparison.OrdinalIgnoreCase)) tags.Add("new-test");
            if (text.Contains("pck", StringComparison.OrdinalIgnoreCase)) tags.Add("pck");
            if (text.Contains("gdextension", StringComparison.OrdinalIgnoreCase)) tags.Add("GDExtension");
        }
        else if (engine == "unity_legacy")
        {
            tags.Add("Unity");
            tags.Add("2023 Legacy");
            if (text.Contains("BepInEx", StringComparison.OrdinalIgnoreCase)) tags.Add("BepInEx");
        }
        else if (engine == "unity_beta")
        {
            tags.Add("Unity");
            tags.Add("2024 Beta");
            if (text.Contains("BepInEx", StringComparison.OrdinalIgnoreCase)) tags.Add("BepInEx");
        }
        else
        {
            tags.Add("Unverified");
        }

        return tags;
    }

    private static string? ExtractLatestReleaseVersion(string releasesJson)
    {
        if (string.IsNullOrWhiteSpace(releasesJson))
            return null;

        try
        {
            using var document = JsonDocument.Parse(releasesJson);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                return null;

            foreach (var release in document.RootElement.EnumerateArray())
            {
                var tag = GetString(release, "tag_name");
                if (!string.IsNullOrWhiteSpace(tag))
                    return tag;
            }
        }
        catch (Exception ex)
        {
            LauncherLogger.Warning($"Live GitHub release version parsing failed: {ex.GetBaseException().Message}");
        }

        return null;
    }

    private static string? ExtractHtmlTitle(string html)
    {
        var match = Regex.Match(html ?? string.Empty, @"<title[^>]*>(?<value>.*?)</title>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        return match.Success
            ? System.Net.WebUtility.HtmlDecode(Regex.Replace(match.Groups["value"].Value, @"\s+", " ").Trim())
            : null;
    }

    private static string? ExtractMetaDescription(string html)
    {
        var match = Regex.Match(
            html ?? string.Empty,
            @"<meta[^>]+(?:name|property)=[""'](?:description|og:description)[""'][^>]+content=[""'](?<value>.*?)[""']",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        return match.Success
            ? System.Net.WebUtility.HtmlDecode(Regex.Replace(match.Groups["value"].Value, @"\s+", " ").Trim())
            : null;
    }

    private static string? GetString(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) &&
               value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static int GetInt(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.TryGetInt32(out var number)
            ? number
            : 0;

    private static DateTimeOffset? ParseDate(string? value) =>
        DateTimeOffset.TryParse(value, out var parsed) ? parsed : null;
}
