using ChatCraft.Domain.Models.Automation;
using ChatCraft.Domain.Models.Delivery;
using ChatCraft.Domain.Models.Job;
using ChatCraft.Domain.Enums;
using Xunit;

namespace ChatCraft.Domain.Tests;

public class AutomationRuleSelectorTests
{
    [Fact]
    public void SelectsMediaSpecificBeforeKeywordAndCreationOrder()
    {
        var account = Guid.NewGuid();
        var oldKeyword = Rule(account, "00000000-0000-0000-0000-000000000002", ["café"], [], DateTimeOffset.UtcNow.AddDays(-2));
        var recentKeyword = Rule(account, "00000000-0000-0000-0000-000000000003", ["promo"], [], DateTimeOffset.UtcNow.AddDays(-1));
        var mediaRule = Rule(account, "00000000-0000-0000-0000-000000000001", [], ["media-42"], DateTimeOffset.UtcNow);

        var selected = AutomationRuleSelector.Select([oldKeyword, recentKeyword, mediaRule], account, "media-42", "Promoção do café!");

        Assert.Same(mediaRule, selected);
    }

    [Fact]
    public void MatchesWholeKeywordsIgnoringAccentsAndCase()
    {
        var account = Guid.NewGuid();
        var rule = Rule(account, "00000000-0000-0000-0000-000000000001", [" café "], [], DateTimeOffset.UtcNow);

        Assert.Same(rule, AutomationRuleSelector.Select([rule], account, "media", "Quero CAFÉ agora"));
        Assert.Null(AutomationRuleSelector.Select([rule], account, "media", "cafeteria"));
    }

    [Fact]
    public void UsesLatestRevisionAndDoesNotFallBackWhenRuleIsPaused()
    {
        var account = Guid.NewGuid();
        var createdAt = DateTimeOffset.UtcNow.AddDays(-10);
        var rule = Rule(account, "00000000-0000-0000-0000-000000000001", ["oferta"], [], createdAt);
        rule.Edit(Revision(rule.Id, account, 2, ["novo"], []));

        Assert.Equal(createdAt, rule.CreatedAtUtc);
        Assert.Null(AutomationRuleSelector.Select([rule], account, "media", "oferta"));
        Assert.Same(rule, AutomationRuleSelector.Select([rule], account, "media", "novo"));
        rule.Pause();
        Assert.Null(AutomationRuleSelector.Select([rule], account, "media", "novo"));
    }

    [Fact]
    public void StoresInteractionBeforeApplyingRequiredFollowGate()
    {
        var delivery = new Delivery(Guid.NewGuid(), Guid.NewGuid(), 1, "comment-1", "media-1", DateTimeOffset.UtcNow, "igsid");
        delivery.AcceptInitialMessage(DateTimeOffset.UtcNow);
        delivery.RecordInteraction(Guid.NewGuid(), DateTimeOffset.UtcNow, requiresFollowConfirmation: true);

        Assert.Equal(DeliveryStatus.AwaitingFollow, delivery.Status);
        Assert.NotNull(delivery.ContactId);
        Assert.NotNull(delivery.InteractionAtUtc);
        delivery.ConfirmFollow();
        Assert.Equal(DeliveryStatus.Ready, delivery.Status);
    }

    [Fact]
    public void AllowsAtMostThreeFollowerRechecks()
    {
        var delivery = new Delivery(Guid.NewGuid(), Guid.NewGuid(), 1, "comment-1", "media-1", DateTimeOffset.UtcNow, "igsid");
        delivery.AcceptInitialMessage(DateTimeOffset.UtcNow);
        delivery.RecordInteraction(Guid.NewGuid(), DateTimeOffset.UtcNow, requiresFollowConfirmation: true);

        Assert.True(delivery.TryStartFollowerRecheck());
        Assert.True(delivery.TryStartFollowerRecheck());
        Assert.True(delivery.TryStartFollowerRecheck());
        Assert.False(delivery.TryStartFollowerRecheck());
        Assert.Equal(DeliveryStatus.AwaitingFollow, delivery.Status);
    }

    [Fact]
    public void RejectsInteractionThatPredatesAcceptedPrivateReply()
    {
        var commentAt = DateTimeOffset.UtcNow.AddMinutes(-2);
        var delivery = new Delivery(Guid.NewGuid(), Guid.NewGuid(), 1, "comment-1", "media-1", commentAt, "igsid");
        var acceptedAt = commentAt.AddMinutes(1);
        delivery.AcceptInitialMessage(acceptedAt);

        Assert.False(delivery.CanAcceptInteraction(acceptedAt.AddTicks(-1)));
        Assert.True(delivery.CanAcceptInteraction(acceptedAt));
    }

    [Fact]
    public void KeepsRevisionContentReadOnlyAndRejectsAnotherAccount()
    {
        var account = Guid.NewGuid();
        var rule = Rule(account, "00000000-0000-0000-0000-000000000001", ["termo"], ["media"], DateTimeOffset.UtcNow);
        var keywords = Assert.IsAssignableFrom<IList<string>>(rule.Current.Keywords);

        Assert.Throws<NotSupportedException>(() => keywords[0] = "alterado");
        Assert.Throws<ArgumentException>(() => rule.Edit(Revision(rule.Id, Guid.NewGuid(), 2, ["outro"], [])));
    }

    [Fact]
    public void FencesStaleQueueLeaseAndMarksStartedWorkUncertainOnRecovery()
    {
        var now = DateTimeOffset.UtcNow;
        var job = new QueueJob(Guid.NewGuid(), "first:comment", EJobType.Comment, EJobStatus.Queued, now, DateTimeOffset.MinValue, 0, 0, Guid.NewGuid());
        Assert.True(job.TryLease(now, TimeSpan.FromSeconds(30)));
        var firstVersion = job.LeaseVersion;
        Assert.True(job.MarkDispatchStarted(firstVersion, now.AddSeconds(1)));
        Assert.False(job.Complete(firstVersion - 1));
        Assert.False(job.TryLease(now.AddMinutes(1), TimeSpan.FromSeconds(30)));
        Assert.True(job.MarkUncertain(firstVersion));
        Assert.Equal(EJobStatus.Uncertain, job.Status);
    }

    [Fact]
    public void SuppressesReminderAfterTrackedLinkOpening()
    {
        var delivery = new Delivery(Guid.NewGuid(), Guid.NewGuid(), 1, "comment-1", "media-1", DateTimeOffset.UtcNow, "igsid");
        delivery.AcceptInitialMessage(DateTimeOffset.UtcNow);
        delivery.RecordInteraction(Guid.NewGuid(), DateTimeOffset.UtcNow, requiresFollowConfirmation: false);
        delivery.MarkMaterialSent(DateTimeOffset.UtcNow);
        delivery.RecordOpen(DateTimeOffset.UtcNow);

        Assert.False(delivery.TryBeginReminder(DateTimeOffset.UtcNow.AddDays(1)));
        Assert.NotNull(delivery.FirstOpenedAtUtc);
    }

    private static AutomationRule Rule(Guid account, string id, IReadOnlyCollection<string> keywords, IReadOnlyCollection<string> mediaIds, DateTimeOffset createdAt)
    {
        var guid = Guid.Parse(id);
        var revision = Revision(guid, account, 1, keywords, mediaIds, createdAt);
        return new AutomationRule(guid, account, id, true, createdAt, revision);
    }

    private static AutomationRevision Revision(Guid rule, Guid account, int version, IReadOnlyCollection<string> keywords,
        IReadOnlyCollection<string> mediaIds, DateTimeOffset? createdAt = null) =>
        new(rule, account, version, keywords, mediaIds, createdAt ?? DateTimeOffset.UtcNow, "oi", "", false, "", "material", "https://example.com/arquivo", "", 0);
}
