namespace ChatCraft.Application.Policies;

/// <summary>
/// Evaluates the provider messaging windows using UTC timestamps supplied by the caller.
/// </summary>
public static class MessagingWindowPolicy
{
    public static readonly TimeSpan InitialReplyWindow = TimeSpan.FromDays(7);
    public static readonly TimeSpan InteractionWindow = TimeSpan.FromHours(24);

    public static MessagingWindowDecision EvaluateInitialReply(
        DateTimeOffset commentCreatedAtUtc,
        DateTimeOffset nowUtc)
    {
        if (!HasTimestamp(commentCreatedAtUtc) || !HasTimestamp(nowUtc))
        {
            return MessagingWindowDecision.Ineligible(MessagingWindowFailureReason.MissingTimestamp);
        }

        var now = nowUtc.ToUniversalTime();
        var commentCreated = commentCreatedAtUtc.ToUniversalTime();

        if (commentCreated > now)
        {
            return MessagingWindowDecision.Ineligible(MessagingWindowFailureReason.CommentTimestampInFuture);
        }

        return now - commentCreated <= InitialReplyWindow
            ? MessagingWindowDecision.Eligible()
            : MessagingWindowDecision.Ineligible(MessagingWindowFailureReason.CommentWindowExpired);
    }

    public static MessagingWindowDecision EvaluateAfterInteraction(
        DateTimeOffset commentCreatedAtUtc,
        DateTimeOffset interactionAtUtc,
        DateTimeOffset nowUtc)
    {
        if (!HasTimestamp(commentCreatedAtUtc) || !HasTimestamp(interactionAtUtc) || !HasTimestamp(nowUtc))
        {
            return MessagingWindowDecision.Ineligible(MessagingWindowFailureReason.MissingTimestamp);
        }

        var now = nowUtc.ToUniversalTime();
        var commentCreated = commentCreatedAtUtc.ToUniversalTime();
        var interaction = interactionAtUtc.ToUniversalTime();

        if (commentCreated > now)
        {
            return MessagingWindowDecision.Ineligible(MessagingWindowFailureReason.CommentTimestampInFuture);
        }

        if (interaction < commentCreated)
        {
            return MessagingWindowDecision.Ineligible(MessagingWindowFailureReason.InteractionBeforeComment);
        }

        if (interaction > now)
        {
            return MessagingWindowDecision.Ineligible(MessagingWindowFailureReason.InteractionTimestampInFuture);
        }

        return now - interaction <= InteractionWindow
            ? MessagingWindowDecision.Eligible()
            : MessagingWindowDecision.Ineligible(MessagingWindowFailureReason.InteractionWindowExpired);
    }

    private static bool HasTimestamp(DateTimeOffset timestamp) => timestamp != DateTimeOffset.MinValue;
}
