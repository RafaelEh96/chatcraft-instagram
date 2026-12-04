namespace ChatCraft.Domain.Models.Event;

public class CommentReceived : InboundEvent
{
    public string CommentId { get; private set; } = string.Empty;
    public string MediaId { get; private set; } = string.Empty;
    public string? AuthorIgsId { get; private set; }
    public string Text { get; private set; } = string.Empty;

    public CommentReceived()
    {
        
    }

    public CommentReceived(
        Guid accountId,
        string eventKey,
        DateTimeOffset receivedAtUtc,
        DateTimeOffset? occurredAtUtc,
        string payload,
        string commentId,
        string mediaId,
        string? authorIgsId,
        string text) : base(accountId, eventKey, receivedAtUtc, occurredAtUtc, payload)
    {
        CommentId = commentId;
        MediaId = mediaId;
        AuthorIgsId = authorIgsId;
        Text = text;
    }
}
