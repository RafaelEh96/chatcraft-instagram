using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace ChatCraft.Contracts.Panel;

public sealed record PanelFeatures(bool FollowerLookupValidated, bool MetaConfigured = false, string CompanyName = "", bool IsAdmin = false);
public sealed record CompanyInfo(Guid Id, string Name, bool IsAdmin);
public sealed record MemberInfo(Guid Id, string Username, bool IsAdmin);
public sealed record CompanyList(Guid ActiveId, CompanyInfo[] Companies, MemberInfo[] Members);
public sealed record CompanyRequest(string Name, string Code);
public sealed record IdRequest(Guid Id);
public sealed record InviteResponse(string Code);
public sealed record PauseRuleRequest(Guid AccountId, Guid RuleId, [property: JsonRequired] bool Paused);
public sealed record PanelError(string Message);

public sealed class AutomationEditModel
{
    public const int ReminderDelayMinimumMinutes = 1;
    public const int ReminderDelayMaximumMinutes = 1439;
    public const int ReminderDelayDefaultMinutes = 60;
    public Guid? RuleId { get; set; }
    public int? ExpectedRevision { get; set; }
    public Guid AccountId { get; set; }
    public bool AnyMedia { get; set; } = true;
    [Required, StringLength(120)] public string Name { get; set; } = "";
    [StringLength(2000)] public string Keywords { get; set; } = "";
    [StringLength(4000)] public string MediaIds { get; set; } = "";
    [Required, StringLength(1000)] public string InitialMessage { get; set; } = "Responda QUERO para receber o material.";
    [StringLength(20)] public string InitialButtonText { get; set; } = "Já respondi";
    public bool RequiresFollow { get; set; }
    [StringLength(1000)] public string FollowPrompt { get; set; } = "Siga o perfil e confirme para continuar.";
    [Required, StringLength(1000)] public string DeliveryMessage { get; set; } = "Aqui está o material: {link}";
    [Required, Url, StringLength(2048)] public string DestinationUrl { get; set; } = "https://example.com/material";
    [StringLength(1000)] public string ReminderMessage { get; set; } = "Conseguiu acessar o material?";
    [Range(0, ReminderDelayMaximumMinutes)] public int ReminderDelayMinutes { get; set; } = ReminderDelayDefaultMinutes;
}

public sealed record PanelAccount(Guid Id, string MetaAccountId, bool IsOperational, bool HasUsableCredential);
public sealed record PanelRule(Guid Id, Guid AccountId, string Name, bool IsEnabled, int CurrentRevision, PanelRevision Current);
public sealed record PanelRevision(IReadOnlyList<string> Keywords, IReadOnlyList<string> MediaIds, string InitialMessage,
    string InitialButtonText, bool RequiresFollow, string FollowPrompt, string DeliveryMessage, string DestinationUrl,
    string ReminderMessage, int ReminderDelayMinutes);
public sealed record InstagramMediaItem(string Id, string Type, string Caption, string? ThumbnailUrl, string? Permalink, DateTimeOffset? CreatedAtUtc);
public sealed record MediaCatalogResult(IReadOnlyList<InstagramMediaItem> Items, bool HasMore, bool IsAvailable, bool NeedsReconnect, string? Error);
