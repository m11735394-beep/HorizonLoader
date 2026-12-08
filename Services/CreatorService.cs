using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace HorizonLoader.Services;

public sealed class CreatorVerificationResult
{
    public bool IsVerified { get; init; }
    public bool IsOffline { get; init; }
    public string DisplayName { get; init; } = string.Empty;
    public string BadgeTitle { get; init; } = "Creator";
    public string Message { get; init; } = string.Empty;
}

public static class CreatorService
{
    public const string FounderFallbackKey = "HORIZON-FOUNDER-2026";
    private const string VerificationEndpoint = "https://horizon-online.moshakm.workers.dev/creator/verify";

    public static async Task<CreatorVerificationResult> VerifyKeyAsync(
        string key,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("Creator key cannot be empty.", nameof(key));

        try
        {
            var payload = JsonSerializer.Serialize(new { key = key.Trim() });
            using var request = new HttpRequestMessage(HttpMethod.Post, VerificationEndpoint)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(12));

            using var response = await ModService.SharedHttpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                timeout.Token).ConfigureAwait(false);

            var responseBody = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            if ((int)response.StatusCode >= 500 ||
                response.StatusCode == HttpStatusCode.RequestTimeout ||
                (int)response.StatusCode == 429)
            {
                return new CreatorVerificationResult
                {
                    IsOffline = true,
                    Message = "Сервер перевірки тимчасово недоступний."
                };
            }

            if (!response.IsSuccessStatusCode)
            {
                return new CreatorVerificationResult
                {
                    Message = ReadServerError(responseBody) ??
                        "Сервер не підтвердив ключ креатора (" + (int)response.StatusCode + ")."
                };
            }

            using var document = JsonDocument.Parse(responseBody);
            var root = document.RootElement;
            var data = TryGetObject(root, "data", "result", "creator") ?? root;
            var verified = ReadBoolean(
                data,
                "verified", "isVerified", "isCreatorVerified", "is_creator_verified",
                "success", "ok", "valid", "is_valid", "status");
            if (!verified && !data.Equals(root))
            {
                // Some Workers wrap creator metadata in { creator: ... } and keep
                // the verification flag on the outer response object.
                verified = ReadBoolean(root, "verified", "isVerified", "isCreatorVerified",
                    "is_creator_verified", "success", "ok", "valid", "is_valid", "status");
            }

            return new CreatorVerificationResult
            {
                IsVerified = verified,
                DisplayName = ReadString(
                    data,
                    "creatorDisplayName", "creator_display_name", "displayName", "display_name",
                    "creatorName", "creator_name", "name") ?? string.Empty,
                BadgeTitle = ReadString(
                    data,
                    "creatorBadgeTitle", "creator_badge_title", "badgeTitle", "badge_title",
                    "badge", "title") ?? "Creator",
                Message = verified
                    ? string.Empty
                    : ReadString(data, "message", "error", "detail") ?? "Сервер не підтвердив цей ключ креатора."
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new CreatorVerificationResult
            {
                IsOffline = true,
                Message = "Час очікування сервера перевірки вичерпано."
            };
        }
        catch (HttpRequestException ex)
        {
            return new CreatorVerificationResult
            {
                IsOffline = true,
                Message = "Сервер перевірки недоступний: " + ex.Message
            };
        }
        catch (JsonException ex)
        {
            return new CreatorVerificationResult
            {
                Message = "Сервер повернув некоректну відповідь: " + ex.Message
            };
        }
    }

    private static JsonElement? TryGetObject(JsonElement source, params string[] names)
    {
        if (source.ValueKind != JsonValueKind.Object)
            return null;

        foreach (var property in source.EnumerateObject())
        {
            foreach (var name in names)
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase) &&
                    property.Value.ValueKind == JsonValueKind.Object)
                    return property.Value;
            }
        }

        return null;
    }

    private static bool ReadBoolean(JsonElement source, params string[] names)
    {
        if (source.ValueKind != JsonValueKind.Object)
            return false;

        foreach (var property in source.EnumerateObject())
        {
            foreach (var name in names)
            {
                if (!string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (property.Value.ValueKind == JsonValueKind.True)
                    return true;
                if (property.Value.ValueKind == JsonValueKind.False)
                    return false;
                if (property.Value.ValueKind == JsonValueKind.String)
                {
                    var value = property.Value.GetString();
                    if (bool.TryParse(value, out var parsed))
                        return parsed;
                    return string.Equals(value, "verified", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(value, "active", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(value, "valid", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(value, "success", StringComparison.OrdinalIgnoreCase);
                }
                if (property.Value.ValueKind == JsonValueKind.Number &&
                    property.Value.TryGetInt32(out var number))
                    return number != 0;
            }
        }

        return false;
    }

    private static string? ReadString(JsonElement source, params string[] names)
    {
        if (source.ValueKind != JsonValueKind.Object)
            return null;

        foreach (var property in source.EnumerateObject())
        {
            foreach (var name in names)
            {
                if (!string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (property.Value.ValueKind == JsonValueKind.String)
                    return property.Value.GetString();
            }
        }

        return null;
    }

    private static string? ReadServerError(string responseBody)
    {
        try
        {
            using var document = JsonDocument.Parse(responseBody);
            return ReadString(document.RootElement, "message", "error", "detail");
        }
        catch
        {
            return string.IsNullOrWhiteSpace(responseBody)
                ? null
                : responseBody.Length <= 240 ? responseBody : responseBody.Substring(0, 240);
        }
    }
}
