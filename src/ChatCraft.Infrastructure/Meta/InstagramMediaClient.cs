using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace ChatCraft.Infrastructure.Meta;

public interface IInstagramMediaClient
{
    Task<MediaCatalogResult> GetAsync(string metaAccountId, string token, CancellationToken cancellationToken);
}

public sealed class InstagramMediaClient(IHttpClientFactory clients) : IInstagramMediaClient
{
    private const int PageSize = 25;
    private const int MaxPages = 3;
    private const string Fields = "id,caption,media_type,media_product_type,media_url,thumbnail_url,permalink,timestamp,children{media_url,thumbnail_url,media_type}";

    public async Task<MediaCatalogResult> GetAsync(string metaAccountId, string token, CancellationToken cancellationToken)
    {
        var items = new List<InstagramMediaItem>();
        var cursor = (string?)null;
        try
        {
            using var client = clients.CreateClient("chatcraft-graph");
            for (var page = 0; page < MaxPages; page++)
            {
                var endpoint = QueryHelpers.AddQueryString($"{Uri.EscapeDataString(metaAccountId)}/media", new Dictionary<string, string?>
                {
                    ["fields"] = Fields,
                    ["limit"] = PageSize.ToString(CultureInfo.InvariantCulture),
                    ["after"] = cursor
                }.Where(x => x.Value is not null).ToDictionary(x => x.Key, x => x.Value));
                using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    var reconnect = (int)response.StatusCode is 401 or 403;
                    return new MediaCatalogResult(items, false, false, reconnect,
                        reconnect ? "A Meta recusou a credencial ou a permissão. Reconecte a conta para tentar novamente." : "Não foi possível consultar as mídias agora. Tente novamente em instantes.");
                }

                await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var json = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken);
                if (json.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
                    foreach (var element in data.EnumerateArray())
                        if (TryParseMedia(element, out var item)) items.Add(item);

                cursor = ReadNextCursor(json.RootElement);
                if (string.IsNullOrEmpty(cursor))
                    return new MediaCatalogResult(items, false, true, false, null);
            }

            return new MediaCatalogResult(items, !string.IsNullOrEmpty(cursor), true, false, null);
        }
        catch (HttpRequestException)
        {
            return new MediaCatalogResult(items, false, false, false, "Não foi possível acessar a Meta. Verifique a conexão e tente novamente.");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new MediaCatalogResult(items, false, false, false, "A consulta à Meta demorou demais. Tente novamente.");
        }
    }

    private static string? ReadNextCursor(JsonElement root)
    {
        if (!root.TryGetProperty("paging", out var paging) || !paging.TryGetProperty("cursors", out var cursors)
            || !cursors.TryGetProperty("after", out var after) || after.ValueKind != JsonValueKind.String) return null;
        var value = after.GetString();
        return string.IsNullOrWhiteSpace(value) || value.Length > 2048 || value.Any(char.IsControl) ? null : value;
    }

    private static bool TryParseMedia(JsonElement element, out InstagramMediaItem item)
    {
        item = default!;
        var id = ReadString(element, "id");
        var type = ReadString(element, "media_type");
        var product = ReadString(element, "media_product_type");
        if (string.IsNullOrWhiteSpace(id) || type is not ("IMAGE" or "VIDEO" or "CAROUSEL_ALBUM")
            || product is "STORY" or "AD") return false;

        var timestamp = DateTimeOffset.TryParse(ReadString(element, "timestamp"), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed) ? parsed : (DateTimeOffset?)null;
        var preview = type == "VIDEO"
            ? ReadString(element, "thumbnail_url") ?? ReadString(element, "media_url")
            : ReadString(element, "media_url") ?? ReadFirstChildPreview(element);
        if (!IsSafeMediaUrl(preview)) preview = null;
        item = new InstagramMediaItem(id, type == "VIDEO" && product == "REELS" ? "Reel" : type switch
        {
            "VIDEO" => "Vídeo",
            "CAROUSEL_ALBUM" => "Carrossel",
            _ => "Foto"
        }, ReadString(element, "caption") ?? "", preview, ReadString(element, "permalink"), timestamp);
        return true;
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string? ReadFirstChildPreview(JsonElement element)
    {
        if (!element.TryGetProperty("children", out var children) || !children.TryGetProperty("data", out var data)
            || data.ValueKind != JsonValueKind.Array || data.GetArrayLength() == 0) return null;
        var first = data[0];
        return ReadString(first, "thumbnail_url") ?? ReadString(first, "media_url");
    }

    private static bool IsSafeMediaUrl(string? value) => Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && (uri.Host.EndsWith(".fbcdn.net", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".cdninstagram.com", StringComparison.OrdinalIgnoreCase));
}

public sealed record InstagramMediaItem(string Id, string Type, string Caption, string? ThumbnailUrl, string? Permalink, DateTimeOffset? CreatedAtUtc);
public sealed record MediaCatalogResult(IReadOnlyList<InstagramMediaItem> Items, bool HasMore, bool IsAvailable, bool NeedsReconnect, string? Error);
