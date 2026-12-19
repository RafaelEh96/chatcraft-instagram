using ChatCraft.Domain.Enums;
using ChatCraft.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace ChatCraft.Repository;

public sealed record OperationCounts(int Queued, int Uncertain, int OperationalAccounts);

public sealed class OperationsRepository(ChatCraftContext db)
{
    public Task MigrateAsync(CancellationToken ct) => db.Database.MigrateAsync(ct);

    public Task<bool> IsReadyAsync(CancellationToken ct) => db.Database.CanConnectAsync(ct);

    public async Task<OperationCounts> CountAsync(CancellationToken ct) => new(
        await db.QueueJobs.CountAsync(x => x.Status == EJobStatus.Queued, ct),
        await db.QueueJobs.CountAsync(x => x.Status == EJobStatus.Uncertain, ct),
        await db.InstagramAccounts.CountAsync(x => x.Status == EConnectionStatus.Operational, ct));
}
