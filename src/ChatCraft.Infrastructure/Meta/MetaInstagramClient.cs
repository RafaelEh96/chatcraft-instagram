using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace ChatCraft.Infrastructure.Meta;

public sealed class MetaInstagramClient(HttpClient httpClient, MetaApiOptions options) : IMetaInstagramClient
{
    public async Task<MetaAccessToken> ExchangeCodeAsync(string code, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(options.AppId) || string.IsNullOrWhiteSpace(options.AppSecret) || string.IsNullOrWhiteSpace(options.RedirectUri))
            throw new InvalidOperationException("Meta OAuth não está configurado.");
        var path = options.ExpandPath(options.OAuthTokenPath);
        var uri = QueryHelpers.AddQueryString(path, new Dictionary<string, string?>
        {
            ["client_id"] = options.AppId, ["client_secret"] = options.AppSecret,
            ["redirect_uri"] = options.RedirectUri, ["code"] = code
        });
        using var response = await httpClient.GetAsync(uri, cancellationToken);
        await EnsureSuccess(response, cancellationToken);
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        var token = json.RootElement.GetProperty("access_token").GetString() ?? throw new InvalidOperationException("Meta retornou token vazio.");
        DateTimeOffset? expires = json.RootElement.TryGetProperty("expires_in", out var seconds) && seconds.TryGetInt64(out var value)
            ? DateTimeOffset.UtcNow.AddSeconds(value) : null;
        return new MetaAccessToken(token, expires);
    }

    public async Task<string> GetClientBusinessIdAsync(string token, CancellationToken cancellationToken)
    {
        using var request = AuthorizedRequest(HttpMethod.Get, "me?fields=client_business_id", token);
        using var response = await httpClient.SendAsync(request, cancellationToken);
        await EnsureSuccess(response, cancellationToken);
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        return json.RootElement.TryGetProperty("client_business_id", out var businessId) ? businessId.GetString() ?? "" : "";
    }

    public async Task<IReadOnlyList<MetaInstagramAsset>> GetAssignedInstagramAccountsAsync(string token, CancellationToken cancellationToken)
    {
        var path = options.ExpandPath(options.AssignedAccountsPath) + "?fields=id,username";
        using var request = AuthorizedRequest(HttpMethod.Get, path, token);
        using var response = await httpClient.SendAsync(request, cancellationToken);
        await EnsureSuccess(response, cancellationToken);
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        return json.RootElement.GetProperty("data").EnumerateArray()
            .Where(x => x.TryGetProperty("id", out _) && x.TryGetProperty("username", out _))
            .Select(x => new MetaInstagramAsset(x.GetProperty("id").GetString() ?? "", x.GetProperty("username").GetString() ?? ""))
            .Where(x => x.Id.Length > 0).ToArray();
    }

    public async Task SubscribeAccountAsync(string accountId, string token, CancellationToken cancellationToken)
    {
        var path = options.ExpandPath(options.SubscribePathTemplate, ("accountId", accountId)) + "?subscribed_fields=comments,messages,messaging_postbacks";
        using var request = AuthorizedRequest(HttpMethod.Post, path, token);
        using var response = await httpClient.SendAsync(request, cancellationToken);
        await EnsureSuccess(response, cancellationToken);
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        if (!json.RootElement.TryGetProperty("success", out var success) || success.ValueKind != JsonValueKind.True)
            throw new MetaApiException((int)response.StatusCode, response.Headers.RetryAfter?.Delta);
    }

    public async Task<string> SendPrivateReplyAsync(string accountId, string commentId, string text, string token, CancellationToken cancellationToken)
    {
        var path = options.ExpandPath(options.PrivateRepliesPathTemplate, ("accountId", accountId));
        return await PostAsync(path, token, new { recipient = new { comment_id = commentId }, message = new { text } }, cancellationToken);
    }

    public async Task<string> SendTextMessageAsync(string accountId, string recipientIgsid, string text, string token, CancellationToken cancellationToken)
    {
        var path = options.ExpandPath(options.MessagesPathTemplate, ("accountId", accountId));
        return await PostAsync(path, token, new { recipient = new { id = recipientIgsid }, message = new { text } }, cancellationToken);
    }

    public async Task<DateTimeOffset?> GetCommentCreatedAtAsync(string commentId, string token, CancellationToken cancellationToken)
    {
        var path = options.ExpandPath(options.CommentPathTemplate, ("commentId", commentId)) + "?fields=timestamp";
        using var request = AuthorizedRequest(HttpMethod.Get, path, token);
        using var response = await httpClient.SendAsync(request, cancellationToken);
        await EnsureSuccess(response, cancellationToken);
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        if (!json.RootElement.TryGetProperty("timestamp", out var timestamp) || timestamp.ValueKind != JsonValueKind.String) return null;
        return DateTimeOffset.TryParse(timestamp.GetString(), out var result) ? result.ToUniversalTime() : null;
    }

    public async Task<MetaFollowerStatus> GetFollowerStatusAsync(string igsid, string token, CancellationToken cancellationToken)
    {
        var path = options.ExpandPath(options.FollowerStatusPathTemplate, ("igsid", igsid));
        using var request = AuthorizedRequest(HttpMethod.Get, path, token);
        using var response = await httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            try { await EnsureSuccess(response, cancellationToken); }
            catch (MetaApiException error) when (error.GraphErrorCode == 190 || error.StatusCode == 401) { throw; }
            catch (MetaApiException) { return MetaFollowerStatus.Unavailable; }
        }
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        if (!json.RootElement.TryGetProperty("is_user_follow_business", out var following) || following.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return MetaFollowerStatus.Unavailable;
        return following.GetBoolean() ? MetaFollowerStatus.Following : MetaFollowerStatus.NotFollowing;
    }

    private async Task<string> PostAsync(string path, string token, object payload, CancellationToken cancellationToken)
    {
        using var request = AuthorizedRequest(HttpMethod.Post, path, token);
        request.Content = JsonContent.Create(payload);
        using var response = await httpClient.SendAsync(request, cancellationToken);
        await EnsureSuccess(response, cancellationToken);
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        return json.RootElement.TryGetProperty("message_id", out var messageId) ? messageId.GetString() ?? string.Empty : string.Empty;
    }

    private static HttpRequestMessage AuthorizedRequest(HttpMethod method, string path, string token)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    private static async Task EnsureSuccess(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode) return;
        int? graphErrorCode = null;
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            if (json.RootElement.TryGetProperty("error", out var error)
                && error.TryGetProperty("code", out var code) && code.TryGetInt32(out var value)) graphErrorCode = value;
        }
        catch (JsonException) { }
        catch (InvalidOperationException) { }
        throw new MetaApiException((int)response.StatusCode, response.Headers.RetryAfter?.Delta, graphErrorCode);
    }
}

public sealed class MetaApiException(int statusCode, TimeSpan? retryAfter = null, int? graphErrorCode = null) : Exception($"A Graph API respondeu HTTP {statusCode}.")
{
    public int StatusCode { get; } = statusCode;
    public TimeSpan? RetryAfter { get; } = retryAfter;
    public int? GraphErrorCode { get; } = graphErrorCode;
}
