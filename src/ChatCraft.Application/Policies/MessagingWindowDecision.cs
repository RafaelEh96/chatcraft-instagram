namespace ChatCraft.Application.Policies;

public enum MessagingWindowFailureReason
{
    None,
    MissingTimestamp,
    CommentTimestampInFuture,
    CommentWindowExpired,
    InteractionBeforeComment,
    InteractionTimestampInFuture,
    InteractionWindowExpired
}

public readonly record struct MessagingWindowDecision(
    bool IsEligible,
    MessagingWindowFailureReason FailureReason)
{
    public static MessagingWindowDecision Eligible() => new(true, MessagingWindowFailureReason.None);

    public static MessagingWindowDecision Ineligible(MessagingWindowFailureReason reason) => new(false, reason);
}
