using ChatCraft.Domain.Enums;
using ChatCraft.Domain.Models.Job;
using ChatCraft.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace ChatCraft.Infrastructure.Queue;

public sealed class PostgresJobStore(ChatCraftContext db)
{
    public async Task<LeasedJob?> ReserveNextAsync(DateTimeOffset nowUtc, TimeSpan leaseDuration, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        for (var skipped = 0; skipped < 20; skipped++)
        {
            var jobs = await db.QueueJobs.FromSqlInterpolated($"""
                SELECT * FROM queue_jobs
                WHERE (status = {(short)EJobStatus.Queued} AND due_at_utc <= {nowUtc})
                   OR (status = {(short)EJobStatus.InProgress} AND lease_until_utc <= {nowUtc})
                ORDER BY due_at_utc
                LIMIT 1 FOR UPDATE SKIP LOCKED
                """).ToListAsync(cancellationToken);
            var job = jobs.FirstOrDefault();
            if (job is null) { await transaction.CommitAsync(cancellationToken); return null; }
            if (job.Status == EJobStatus.InProgress && job.DispatchStartedAtUtc is not null)
            {
                job.MarkUncertain(job.LeaseVersion);
                await db.SaveChangesAsync(cancellationToken);
                continue;
            }
            if (!job.TryLease(nowUtc, leaseDuration)) continue;
            await db.SaveChangesAsync(cancellationToken);
            var lease = new LeasedJob(job, job.LeaseVersion);
            await transaction.CommitAsync(cancellationToken);
            return lease;
        }
        await transaction.CommitAsync(cancellationToken);
        return null;
    }
}
