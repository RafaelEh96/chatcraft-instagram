using System.ComponentModel.DataAnnotations;

namespace ChatCraft.Service.Panel;

public sealed record SaveAutomation(
    Guid? RuleId,
    int? ExpectedRevision,
    Guid AccountId,
    bool AnyMedia,
    [property: Required, StringLength(120)] string Name,
    [property: StringLength(2000)] string Keywords,
    [property: StringLength(4000)] string MediaIds,
    [property: Required, StringLength(1000)] string InitialMessage,
    [property: StringLength(20)] string InitialButtonText,
    bool RequiresFollow,
    [property: StringLength(1000)] string FollowPrompt,
    [property: Required, StringLength(1000)] string DeliveryMessage,
    [property: Required, Url, StringLength(2048)] string DestinationUrl,
    [property: StringLength(1000)] string ReminderMessage,
    [property: Range(0, SaveAutomation.ReminderDelayMaximumMinutes)] int ReminderDelayMinutes)
{
    public const int ReminderDelayMinimumMinutes = 1;
    public const int ReminderDelayMaximumMinutes = 1439;
    public const int ReminderDelayDefaultMinutes = 60;
}

public sealed class AutomationException(string message) : Exception(message);
