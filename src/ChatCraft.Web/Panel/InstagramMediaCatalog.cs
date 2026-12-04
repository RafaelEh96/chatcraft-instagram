using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using ChatCraft.Domain.Enums;
using ChatCraft.Infrastructure.Context;
using ChatCraft.Infrastructure.Meta;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ChatCraft.Web.Panel;

public sealed class InstagramMediaCatalog : IDisposable
{
    private readonly AuthenticationStateProvider authentication;
    private readonly OperatorSessionRegistry sessions;
    private readonly IServiceScopeFactory scopes;
    private readonly IHttpClientFactory clients;
    private readonly ICredentialProtector protector;

    public InstagramMediaCatalog(AuthenticationStateProvider authentication, OperatorSessionRegistry sessions,
        IServiceScopeFactory scopes, IHttpClientFactory clients, ICredentialProtector protector)
    {
        this.authentication = authentication;
        this.sessions = sessions;
        this.scopes = scopes;
        this.clients = clients;
        this.protector = protector;
        authentication.AuthenticationStateChanged += OnAuthenticationStateChanged;
    }

    private const int PageSize = 25;
    private const int MaxPages = 3;
    private const string Fields = "id,caption,media_type,media_product_type,media_url,thumbnail_url,permalink,timestamp,children{media_url,thumbnail_url,media_type}";

    public async Task<MediaCatalogResult> GetAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        var user = (await authentication.GetAuthenticationStateAsync()).User;
        var sid = user.FindFirstValue("sid");
        if (user.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(sid) || !sessions.IsActive(sid))
            throw new UnauthorizedAccessException("Sua sessão expirou. Entre novamente.");
        if (accountId == Guid.Empty) throw new PanelOperationException("Selecione uma conta válida.");

        string metaAccountId;
        string token;
        bool operational;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ChatCraftContext>();
            var account = await db.InstagramAccounts.AsNoTracking().Include(x => x.Credentials)
                .SingleOrDefaultAsync(x => x.Id == accountId, cancellationToken)
                ?? throw new PanelOperationException("A conta selecionada não está disponível.");
            var credential = account.Credentials.SingleOrDefault(x => x.Id == account.ActiveCredentialId);
            operational = account.Status == EConnectionStatus.Operational && credential?.IsUsableAt(DateTimeOffset.UtcNow) == true;
            if (!operational || credential is null)
                return new MediaCatalogResult([], false, false, true, "Esta conta precisa ser conectada ou reconectada para consultar as mídias.");
            metaAccountId = account.MetaAccountId;
            token = protector.Unprotect(credential.Ciphertext);
        }

        var items = new List<InstagramMediaItem>();
        var cursor = (string?)null;
        try
        {
            var client = clients.CreateClient("chatcraft-graph");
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

    private void OnAuthenticationStateChanged(Task<Microsoft.AspNetCore.Components.Authorization.AuthenticationState> stateTask)
        => _ = RefreshAuthenticationStateAsync(stateTask);

    private static async Task RefreshAuthenticationStateAsync(Task<Microsoft.AspNetCore.Components.Authorization.AuthenticationState> stateTask)
    {
        try { _ = await stateTask.ConfigureAwait(false); }
        catch (OperationCanceledException) { }
    }

    public void Dispose() => authentication.AuthenticationStateChanged -= OnAuthenticationStateChanged;
}

public sealed record InstagramMediaItem(string Id, string Type, string Caption, string? ThumbnailUrl, string? Permalink, DateTimeOffset? CreatedAtUtc);
public sealed record MediaCatalogResult(IReadOnlyList<InstagramMediaItem> Items, bool HasMore, bool IsAvailable, bool NeedsReconnect, string? Error);
