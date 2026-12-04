using ChatCraft.Domain.Enums;
using ChatCraft.Domain.Models.Event;

namespace ChatCraft.Domain.Models.Job;

public class QueueJob
{
    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public string ActionKey { get; private set; } = string.Empty;
    public EJobType Type { get; private set; }
    public EJobStatus Status { get; private set; }
    public DateTimeOffset DueAtUtc { get; private set; }
    public DateTimeOffset? LeaseUntilUtc { get; private set; }
    public DateTimeOffset? DispatchStartedAtUtc { get; private set; }
    public long LeaseVersion { get; private set; }
    public int AttemptCount { get; private set; }
    public Guid? InboundEventId { get; set; }
    public InboundEvent? InboundEvent { get; set; }

    public QueueJob()
    {
        
    }

    public QueueJob(
        Guid accountId,
        string actionKey,
        EJobType type,
        EJobStatus status,
        DateTimeOffset dueAtUtc,
        DateTimeOffset leaseUntilUtc,
        long leaseVersion,
        int attemptCount,
        Guid? inboundEventId)
    {
        Id = Guid.CreateVersion7();
        AccountId = accountId;
        ActionKey = actionKey;
        Type = type;
        Status = status;
        DueAtUtc = dueAtUtc;
        LeaseUntilUtc = leaseUntilUtc;
        LeaseVersion = leaseVersion;
        AttemptCount = attemptCount;
        InboundEventId = inboundEventId;
    }

    public bool TryLease(DateTimeOffset nowUtc, TimeSpan leaseDuration)
    {
        var now = nowUtc.ToUniversalTime();
        if (Status == EJobStatus.Queued && DueAtUtc > now) return false;
        if (Status == EJobStatus.InProgress && DispatchStartedAtUtc is not null) return false;
        if (Status == EJobStatus.InProgress && (LeaseUntilUtc is null || LeaseUntilUtc > now)) return false;
        if (Status is not (EJobStatus.Queued or EJobStatus.InProgress)) return false;
        Status = EJobStatus.InProgress;
        LeaseUntilUtc = now.Add(leaseDuration);
        LeaseVersion++;
        AttemptCount++;
        DispatchStartedAtUtc = null;
        return true;
    }

    public bool MarkDispatchStarted(long leaseVersion, DateTimeOffset atUtc)
    {
        if (Status != EJobStatus.InProgress || LeaseVersion != leaseVersion || LeaseUntilUtc <= atUtc.ToUniversalTime()) return false;
        DispatchStartedAtUtc = atUtc.ToUniversalTime();
        return true;
    }

    public bool Complete(long leaseVersion)
    {
        if (Status != EJobStatus.InProgress || LeaseVersion != leaseVersion) return false;
        Status = EJobStatus.Completed;
        LeaseUntilUtc = null;
        DispatchStartedAtUtc = null;
        return true;
    }

    public bool Reschedule(long leaseVersion, DateTimeOffset dueAtUtc)
    {
        if (Status != EJobStatus.InProgress || LeaseVersion != leaseVersion) return false;
        Status = EJobStatus.Queued;
        DueAtUtc = dueAtUtc.ToUniversalTime();
        LeaseUntilUtc = null;
        DispatchStartedAtUtc = null;
        return true;
    }

    public bool MarkUncertain(long leaseVersion)
    {
        if (Status != EJobStatus.InProgress || LeaseVersion != leaseVersion) return false;
        Status = EJobStatus.Uncertain;
        LeaseUntilUtc = null;
        DispatchStartedAtUtc = null;
        return true;
    }

    public bool Fail(long leaseVersion)
    {
        if (Status != EJobStatus.InProgress || LeaseVersion != leaseVersion) return false;
        Status = EJobStatus.Failed;
        LeaseUntilUtc = null;
        DispatchStartedAtUtc = null;
        return true;
    }
}
