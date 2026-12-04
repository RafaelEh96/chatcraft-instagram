using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ChatCraft.Infrastructure.Meta;

public abstract record MetaInbound(string MetaAccountId, string EventKey, DateTimeOffset? NotificationAtUtc);
public sealed record MetaComment(string MetaAccountId, string EventKey, string CommentId, string MediaId, string? AuthorIgsid, string Text, DateTimeOffset? NotificationAtUtc)
    : MetaInbound(MetaAccountId, EventKey, NotificationAtUtc);
public sealed record MetaInteraction(string MetaAccountId, string EventKey, string SenderIgsid, string? MessageId, string? ReplyPayload, string? Text, DateTimeOffset? OccurredAtUtc, DateTimeOffset? NotificationAtUtc)
    : MetaInbound(MetaAccountId, EventKey, NotificationAtUtc);

public static class MetaWebhookParser
{
    public static IReadOnlyList<MetaInbound> Parse(ReadOnlyMemory<byte> rawBody)
    {
        using var document = JsonDocument.Parse(rawBody);
        var results = new List<MetaInbound>();
        if (!document.RootElement.TryGetProperty("entry", out var entries) || entries.ValueKind != JsonValueKind.Array) return results;
        foreach (var entry in entries.EnumerateArray())
        {
            var accountId = String(entry, "id");
            if (string.IsNullOrWhiteSpace(accountId)) continue;
            DateTimeOffset? notifiedAt = entry.TryGetProperty("time", out var time) && time.TryGetInt64(out var epoch)
                ? DateTimeOffset.FromUnixTimeSeconds(epoch) : null;
            if (entry.TryGetProperty("changes", out var changes) && changes.ValueKind == JsonValueKind.Array)
            {
                foreach (var change in changes.EnumerateArray())
                {
                    if (String(change, "field") != "comments" || !change.TryGetProperty("value", out var value)) continue;
                    var commentId = String(value, "id");
                    var mediaId = value.TryGetProperty("media", out var media) ? String(media, "id") : String(value, "media_id");
                    if (string.IsNullOrWhiteSpace(commentId) || string.IsNullOrWhiteSpace(mediaId)) continue;
                    var author = value.TryGetProperty("from", out var from) ? String(from, "id") : null;
                    if (author == accountId) continue;
                    results.Add(new MetaComment(accountId, "comment:" + ShortHash(commentId), commentId, mediaId, author, String(value, "text") ?? "", notifiedAt));
                }
            }
            if (!entry.TryGetProperty("messaging", out var messaging) || messaging.ValueKind != JsonValueKind.Array) continue;
            foreach (var item in messaging.EnumerateArray())
            {
                if (item.TryGetProperty("message", out var message))
                {
                    if (message.TryGetProperty("is_echo", out var echo) && echo.ValueKind == JsonValueKind.True) continue;
                    var senderId = item.TryGetProperty("sender", out var sender) ? String(sender, "id") : null;
                    if (string.IsNullOrWhiteSpace(senderId) || senderId == accountId) continue;
                    var messageId = String(message, "mid");
                    var replyPayload = message.TryGetProperty("quick_reply", out var quickReply) ? String(quickReply, "payload") : null;
                    DateTimeOffset? occurredAt = item.TryGetProperty("timestamp", out var timestamp) && timestamp.TryGetInt64(out var epochMilliseconds)
                        ? DateTimeOffset.FromUnixTimeMilliseconds(epochMilliseconds) : null;
                    var eventIdentity = messageId ?? senderId + ":" + occurredAt?.ToUnixTimeMilliseconds() + ":" + String(message, "text");
                    results.Add(new MetaInteraction(accountId, "interaction:" + ShortHash(eventIdentity),
                        senderId, messageId, replyPayload, String(message, "text"), occurredAt, notifiedAt));
                }
                else if (item.TryGetProperty("postback", out var postback))
                {
                    var senderId = item.TryGetProperty("sender", out var sender) ? String(sender, "id") : null;
                    if (string.IsNullOrWhiteSpace(senderId) || senderId == accountId) continue;
                    var payload = String(postback, "payload");
                    DateTimeOffset? occurredAt = item.TryGetProperty("timestamp", out var timestamp) && timestamp.TryGetInt64(out var epochMilliseconds)
                        ? DateTimeOffset.FromUnixTimeMilliseconds(epochMilliseconds) : null;
                    var eventIdentity = senderId + ":" + occurredAt?.ToUnixTimeMilliseconds() + ":" + payload;
                    results.Add(new MetaInteraction(accountId, "interaction:" + ShortHash(eventIdentity), senderId, null, payload, String(postback, "title"), occurredAt, notifiedAt));
                }
            }
        }
        return results;
    }

    private static string? String(JsonElement element, string property) => element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static string ShortHash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant()[..32];
}
