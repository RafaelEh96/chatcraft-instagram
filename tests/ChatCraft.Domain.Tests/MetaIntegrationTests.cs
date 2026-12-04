using System.Net;
using System.Security.Cryptography;
using System.Text;
using ChatCraft.Infrastructure.Meta;
using Xunit;

namespace ChatCraft.Domain.Tests;

public class MetaIntegrationTests
{
    [Fact]
    public void VerifiesWebhookSignatureAgainstRawBody()
    {
        var body = Encoding.UTF8.GetBytes("{\"entry\":[]}");
        var secret = "local-test-secret";
        var signature = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body));

        Assert.True(WebhookSignatureVerifier.Verify(body, $"sha256={signature}", secret));
        Assert.False(WebhookSignatureVerifier.Verify(Encoding.UTF8.GetBytes("{}"), $"sha256={signature}", secret));
        Assert.False(WebhookSignatureVerifier.Verify(body, "sha256=bad", secret));
    }

    [Fact]
    public async Task SendsConservativeCommentPrivateReplyWithTokenOnlyInAuthorizationHeader()
    {
        var handler = new CaptureHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://graph.facebook.com/v24.0/") };
        var client = new MetaInstagramClient(http, new MetaApiOptions());

        var messageId = await client.SendPrivateReplyAsync("acct/1", "comment 7", "Responda esta mensagem.", "test-token", CancellationToken.None);

        Assert.Equal("meta-message", messageId);
        Assert.Equal("https://graph.facebook.com/v24.0/acct%2F1/messages", handler.RequestUri!.ToString());
        Assert.Equal("Bearer test-token", handler.Authorization);
        Assert.DoesNotContain("test-token", handler.RequestUri.ToString());
        Assert.Contains("\"comment_id\":\"comment 7\"", handler.Body);
        Assert.Contains("\"text\":\"Responda esta mensagem.\"", handler.Body);
    }

    [Fact]
    public async Task LooksUpFollowerStatusOnlyThroughTheConfiguredGraphPath()
    {
        var handler = new CaptureHandler("{\"is_user_follow_business\":true}");
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://graph.facebook.com/v24.0/") };
        var client = new MetaInstagramClient(http, new MetaApiOptions { FollowerStatusPathTemplate = "{igsid}?fields=is_user_follow_business" });

        var status = await client.GetFollowerStatusAsync("user-7", "test-token", CancellationToken.None);

        Assert.Equal(MetaFollowerStatus.Following, status);
        Assert.Equal("Bearer test-token", handler.Authorization);
        Assert.Equal("https://graph.facebook.com/v24.0/user-7?fields=is_user_follow_business", handler.RequestUri!.ToString());
    }

    [Fact]
    public async Task PreservesAuthenticationFailureForFollowerCredentialCas()
    {
        var handler = new CaptureHandler("{\"error\":{\"code\":190}}", HttpStatusCode.Unauthorized);
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://graph.facebook.com/v24.0/") };
        var client = new MetaInstagramClient(http, new MetaApiOptions { FollowerStatusPathTemplate = "{igsid}?fields=is_user_follow_business" });

        var error = await Assert.ThrowsAsync<MetaApiException>(() => client.GetFollowerStatusAsync("user-7", "test-token", CancellationToken.None));

        Assert.Equal(190, error.GraphErrorCode);
        Assert.Equal(401, error.StatusCode);
    }

    [Fact]
    public void RejectsAbsoluteOrParentRelativeConfiguredGraphPaths()
    {
        var options = new MetaApiOptions();
        Assert.Throws<InvalidOperationException>(() => options.ExpandPath("https://example.com/{accountId}", ("accountId", "id")));
        Assert.Throws<InvalidOperationException>(() => options.ExpandPath("../{accountId}", ("accountId", "id")));
    }

    [Fact]
    public void ParsesCommentAndExplicitMessageReplyWithoutTreatingNotificationTimeAsCommentTime()
    {
        const string payload = """
            {"object":"instagram","entry":[{"id":"account-1","time":1790000000,"changes":[{"field":"comments","value":{"id":"comment-1","media":{"id":"media-1"},"from":{"id":"igsid-1"},"text":"CAFÉ"}}],"messaging":[{"sender":{"id":"igsid-1"},"timestamp":1790000000123,"message":{"mid":"message-1","text":"quero o material"}}]}]}
            """;

        var events = MetaWebhookParser.Parse(Encoding.UTF8.GetBytes(payload));

        var comment = Assert.IsType<MetaComment>(events[0]);
        Assert.Equal("comment-1", comment.CommentId);
        Assert.Equal("media-1", comment.MediaId);
        Assert.Equal("igsid-1", comment.AuthorIgsid);
        Assert.NotNull(comment.NotificationAtUtc);
        var interaction = Assert.IsType<MetaInteraction>(events[1]);
        Assert.Equal("igsid-1", interaction.SenderIgsid);
        Assert.Equal("message-1", interaction.MessageId);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1790000000123), interaction.OccurredAtUtc);
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public Uri? RequestUri { get; private set; }
        private readonly string responseBody;
        private readonly HttpStatusCode statusCode;
        public CaptureHandler(string responseBody = "{\"message_id\":\"meta-message\"}", HttpStatusCode statusCode = HttpStatusCode.OK)
        { this.responseBody = responseBody; this.statusCode = statusCode; }
        public string? Authorization { get; private set; }
        public string Body { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri;
            Authorization = request.Headers.Authorization?.ToString();
            Body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(statusCode) { Content = new StringContent(responseBody) };
        }
    }
}
