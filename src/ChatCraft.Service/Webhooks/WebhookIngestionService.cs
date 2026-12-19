using System.Text.Json;
using ChatCraft.Domain.Enums;
using ChatCraft.Domain.Models.Automation;
using ChatCraft.Domain.Models.Delivery;
using ChatCraft.Domain.Models.Event;
using ChatCraft.Domain.Models.Job;
using ChatCraft.Infrastructure.Meta;
using ChatCraft.Repository.Webhooks;

namespace ChatCraft.Service.Webhooks;

public sealed class WebhookIngestionService(IInboxRepository inbox, TimeProvider clock)
{
    public async Task<bool> ReceiveAsync(IEnumerable<MetaInbound> events, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        foreach (var inbound in events)
        {
            if (inbound is MetaComment own && own.AuthorIgsid == own.MetaAccountId) continue;
            if (await inbox.FindOperationalAccountAsync(inbound.MetaAccountId, ct) is not Guid accountId
                || await inbox.ExistsAsync(accountId, inbound.EventKey, ct)) continue;

            var stored = inbound switch
            {
                MetaComment comment => await StoreCommentAsync(accountId, comment, now, ct),
                MetaInteraction interaction => await StoreInteractionAsync(accountId, interaction, now, ct),
                _ => true
            };
            if (!stored) return false;
        }
        return true;
    }

    private async Task<bool> StoreCommentAsync(Guid accountId, MetaComment comment, DateTimeOffset now, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(new { comment.CommentId, comment.MediaId, comment.AuthorIgsid, comment.Text });
        var received = new CommentReceived(accountId, comment.EventKey, now, comment.NotificationAtUtc, payload,
            comment.CommentId, comment.MediaId, comment.AuthorIgsid, comment.Text);
        var rules = await inbox.GetRulesAsync(accountId, ct);
        var selected = AutomationRuleSelector.Select(rules, accountId, comment.MediaId, comment.Text);
        if (selected is null) return await inbox.StoreAsync(received, null, null, ct);

        var delivery = new Delivery(accountId, selected.Id, selected.CurrentRevision, comment.CommentId,
            comment.MediaId, DateTimeOffset.MinValue, comment.AuthorIgsid);
        var job = new QueueJob(accountId, $"first:{delivery.Id:N}", EJobType.Comment,
            EJobStatus.Queued, now, DateTimeOffset.MinValue, 0, 0, received.Id);
        return await inbox.StoreAsync(received, delivery, job, ct);
    }

    private Task<bool> StoreInteractionAsync(Guid accountId, MetaInteraction interaction, DateTimeOffset now, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(new { interaction.SenderIgsid, interaction.MessageId, interaction.ReplyPayload, interaction.Text });
        var received = new InteractionReceived(accountId, interaction.EventKey, now, interaction.OccurredAtUtc, payload,
            interaction.SenderIgsid, interaction.ReplyPayload ?? "", interaction.MessageId, interaction.Text ?? "");
        var job = new QueueJob(accountId, $"interaction:{received.Id:N}", EJobType.Interaction,
            EJobStatus.Queued, now, DateTimeOffset.MinValue, 0, 0, received.Id);
        return inbox.StoreAsync(received, null, job, ct);
    }
}
