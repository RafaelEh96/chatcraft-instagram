using ChatCraft.Application.Policies;
using Xunit;

namespace ChatCraft.Domain.Tests;

public sealed class MessagingWindowPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void InitialReplyWindowIncludesSevenDayBoundaryAndExpiresImmediatelyAfter()
    {
        var atBoundary = MessagingWindowPolicy.EvaluateInitialReply(Now.AddDays(-7), Now);
        var afterBoundary = MessagingWindowPolicy.EvaluateInitialReply(Now.AddDays(-7).AddTicks(-1), Now);

        Assert.True(atBoundary.IsEligible);
        Assert.Equal(MessagingWindowFailureReason.None, atBoundary.FailureReason);
        Assert.False(afterBoundary.IsEligible);
        Assert.Equal(MessagingWindowFailureReason.CommentWindowExpired, afterBoundary.FailureReason);
    }

    [Fact]
    public void InteractionWindowIncludesTwentyFourHourBoundaryAndExpiresImmediatelyAfter()
    {
        var commentCreatedAt = Now.AddDays(-8);
        var interactionAtBoundary = Now.AddHours(-24);

        var atBoundary = MessagingWindowPolicy.EvaluateAfterInteraction(commentCreatedAt, interactionAtBoundary, Now);
        var afterBoundary = MessagingWindowPolicy.EvaluateAfterInteraction(
            commentCreatedAt,
            interactionAtBoundary.AddTicks(-1),
            Now);

        Assert.True(atBoundary.IsEligible);
        Assert.Equal(MessagingWindowFailureReason.None, atBoundary.FailureReason);
        Assert.False(afterBoundary.IsEligible);
        Assert.Equal(MessagingWindowFailureReason.InteractionWindowExpired, afterBoundary.FailureReason);
    }

    [Fact]
    public void RejectsCommentOrInteractionTimestampsInTheFuture()
    {
        var futureComment = MessagingWindowPolicy.EvaluateInitialReply(Now.AddTicks(1), Now);
        var futureInteraction = MessagingWindowPolicy.EvaluateAfterInteraction(Now.AddDays(-1), Now.AddTicks(1), Now);

        Assert.False(futureComment.IsEligible);
        Assert.Equal(MessagingWindowFailureReason.CommentTimestampInFuture, futureComment.FailureReason);
        Assert.False(futureInteraction.IsEligible);
        Assert.Equal(MessagingWindowFailureReason.InteractionTimestampInFuture, futureInteraction.FailureReason);
    }

    [Fact]
    public void RejectsInteractionBeforeCommentTimestamp()
    {
        var decision = MessagingWindowPolicy.EvaluateAfterInteraction(
            Now.AddHours(-1),
            Now.AddHours(-1).AddTicks(-1),
            Now);

        Assert.False(decision.IsEligible);
        Assert.Equal(MessagingWindowFailureReason.InteractionBeforeComment, decision.FailureReason);
    }
}
