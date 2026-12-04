namespace ChatCraft.Domain.Models.Automation;

public sealed class AutomationRevision
{
    private string[] _keywords = [];
    private string[] _mediaIds = [];
    public Guid RuleId { get; private set; }
    public Guid AccountId { get; private set; }
    public int Revision { get; private set; }
    public AutomationRule? Rule { get; private set; }
    public IReadOnlyList<string> Keywords => Array.AsReadOnly(_keywords);
    public IReadOnlyList<string> MediaIds => Array.AsReadOnly(_mediaIds);
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public string InitialMessage { get; private set; } = string.Empty;
    public string InitialButtonText { get; private set; } = string.Empty;
    public bool RequiresFollow { get; private set; }
    public string FollowPrompt { get; private set; } = string.Empty;
    public string DeliveryMessage { get; private set; } = string.Empty;
    public string DestinationUrl { get; private set; } = string.Empty;
    public string ReminderMessage { get; private set; } = string.Empty;
    public int ReminderDelayMinutes { get; private set; }

    private AutomationRevision() { }

    public AutomationRevision(Guid ruleId, Guid accountId, int revision, IReadOnlyCollection<string> keywords,
        IReadOnlyCollection<string> mediaIds, DateTimeOffset createdAtUtc, string initialMessage,
        string initialButtonText, bool requiresFollow, string followPrompt, string deliveryMessage,
        string destinationUrl, string reminderMessage, int reminderDelayMinutes)
    {
        if (ruleId == Guid.Empty || accountId == Guid.Empty) throw new ArgumentException("IDs de regra e conta são obrigatórios.");
        if (revision < 1) throw new ArgumentOutOfRangeException(nameof(revision));
        if (reminderDelayMinutes is < 0 or >= 1440) throw new ArgumentOutOfRangeException(nameof(reminderDelayMinutes));
        RuleId = ruleId; AccountId = accountId; Revision = revision;
        _keywords = keywords.Select(KeywordNormalizer.Normalize).Where(x => x.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
        _mediaIds = mediaIds.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct(StringComparer.Ordinal).ToArray();
        CreatedAtUtc = createdAtUtc.ToUniversalTime(); InitialMessage = initialMessage; InitialButtonText = initialButtonText;
        RequiresFollow = requiresFollow; FollowPrompt = followPrompt; DeliveryMessage = deliveryMessage;
        DestinationUrl = destinationUrl; ReminderMessage = reminderMessage; ReminderDelayMinutes = reminderDelayMinutes;
    }
}
