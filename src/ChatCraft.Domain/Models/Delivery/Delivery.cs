namespace ChatCraft.Domain.Models.Delivery;

public enum DeliveryStatus { AwaitingInitialMessage, AwaitingInteraction, AwaitingFollow, Ready, Sent, Closed, Uncertain }

public sealed class Delivery
{
    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public Guid RuleId { get; private set; }
    public int RuleRevision { get; private set; }
    public string CommentId { get; private set; } = string.Empty;
    public string MediaId { get; private set; } = string.Empty;
    public string? ExpectedIgsid { get; private set; }
    public Guid? ContactId { get; private set; }
    public Contact? Contact { get; private set; }
    public DeliveryStatus Status { get; private set; }
    public DateTimeOffset CommentCreatedAtUtc { get; private set; }
    public DateTimeOffset? InitialMessageAcceptedAtUtc { get; private set; }
    public DateTimeOffset? InteractionAtUtc { get; private set; }
    public DateTimeOffset? MaterialSentAtUtc { get; private set; }
    public DateTimeOffset? FirstOpenedAtUtc { get; private set; }
    public DateTimeOffset? ReminderDecisionAtUtc { get; private set; }
    public int FollowerRecheckCount { get; private set; }

    private Delivery() { }
    public Delivery(Guid accountId, Guid ruleId, int ruleRevision, string commentId, string mediaId, DateTimeOffset commentCreatedAtUtc, string? expectedIgsid)
    {
        if (accountId == Guid.Empty || ruleId == Guid.Empty || ruleRevision < 1 || string.IsNullOrWhiteSpace(commentId)) throw new ArgumentException("Entrega inválida.");
        Id = Guid.CreateVersion7(); AccountId = accountId; RuleId = ruleId; RuleRevision = ruleRevision;
        CommentId = commentId; MediaId = mediaId; ExpectedIgsid = expectedIgsid; CommentCreatedAtUtc = commentCreatedAtUtc.ToUniversalTime(); Status = DeliveryStatus.AwaitingInitialMessage;
    }

    public void AcceptInitialMessage(DateTimeOffset acceptedAtUtc)
    {
        if (Status != DeliveryStatus.AwaitingInitialMessage) return;
        InitialMessageAcceptedAtUtc = acceptedAtUtc.ToUniversalTime();
        Status = DeliveryStatus.AwaitingInteraction;
    }
    public bool CanAcceptInteraction(DateTimeOffset occurredAtUtc) =>
        InitialMessageAcceptedAtUtc is { } acceptedAt && occurredAtUtc.ToUniversalTime() >= acceptedAt
        && Status is DeliveryStatus.AwaitingInteraction or DeliveryStatus.AwaitingFollow;
    public void SetCommentCreatedAt(DateTimeOffset createdAtUtc)
    {
        if (CommentCreatedAtUtc != DateTimeOffset.MinValue) throw new InvalidOperationException("O horário de origem do comentário já foi definido.");
        CommentCreatedAtUtc = createdAtUtc.ToUniversalTime();
    }
    public void RecordInteraction(Guid contactId, DateTimeOffset atUtc, bool requiresFollowConfirmation)
    {
        if (Status != DeliveryStatus.AwaitingInteraction) return;
        ContactId = contactId; InteractionAtUtc = atUtc.ToUniversalTime();
        Status = requiresFollowConfirmation ? DeliveryStatus.AwaitingFollow : DeliveryStatus.Ready;
    }
    public void ConfirmFollow() { if (Status == DeliveryStatus.AwaitingFollow) Status = DeliveryStatus.Ready; }
    public bool TryStartFollowerRecheck()
    {
        if (Status != DeliveryStatus.AwaitingFollow || FollowerRecheckCount >= 3) return false;
        FollowerRecheckCount++;
        return true;
    }
    public void MarkMaterialSent(DateTimeOffset atUtc) { if (Status != DeliveryStatus.Ready) throw new InvalidOperationException("Entrega ainda não está elegível."); MaterialSentAtUtc = atUtc.ToUniversalTime(); Status = DeliveryStatus.Sent; }
    public void RecordOpen(DateTimeOffset atUtc) { FirstOpenedAtUtc ??= atUtc.ToUniversalTime(); }
    public bool TryBeginReminder(DateTimeOffset atUtc) { if (FirstOpenedAtUtc is not null || Status != DeliveryStatus.Sent || ReminderDecisionAtUtc is not null) return false; ReminderDecisionAtUtc = atUtc.ToUniversalTime(); return true; }
    public void ResetReminderDecisionForRetry() { ReminderDecisionAtUtc = null; }
    public void Close() { if (Status is not DeliveryStatus.Sent) Status = DeliveryStatus.Closed; }
    public void MarkUncertain() { Status = DeliveryStatus.Uncertain; }
}
