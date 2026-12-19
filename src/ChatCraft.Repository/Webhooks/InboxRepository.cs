using ChatCraft.Domain.Enums;
using ChatCraft.Domain.Models.Automation;
using ChatCraft.Domain.Models.Delivery;
using ChatCraft.Domain.Models.Event;
using ChatCraft.Domain.Models.Job;
using ChatCraft.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace ChatCraft.Repository.Webhooks;

public interface IInboxRepository
{
    Task<Guid?> FindOperationalAccountAsync(string metaId, CancellationToken ct);
    Task<bool> ExistsAsync(Guid accountId, string key, CancellationToken ct);
    Task<IReadOnlyList<AutomationRule>> GetRulesAsync(Guid accountId, CancellationToken ct);
    Task<bool> StoreAsync(InboundEvent inbound, Delivery? delivery, QueueJob? job, CancellationToken ct);
}

public sealed class InboxRepository(ChatCraftContext db) : IInboxRepository
{
    public Task<Guid?> FindOperationalAccountAsync(string metaId, CancellationToken ct) =>
        db.InstagramAccounts.Where(x => x.MetaAccountId == metaId && x.Status == EConnectionStatus.Operational)
            .Select(x => (Guid?)x.Id).SingleOrDefaultAsync(ct);

    public Task<bool> ExistsAsync(Guid accountId, string key, CancellationToken ct) =>
        db.InboundEvents.AnyAsync(x => x.AccountId == accountId && x.EventKey == key, ct);

    public async Task<IReadOnlyList<AutomationRule>> GetRulesAsync(Guid accountId, CancellationToken ct) =>
        await db.AutomationRules.AsNoTracking().Include(x => x.Revisions)
            .Where(x => x.AccountId == accountId && x.IsEnabled).ToListAsync(ct);

    public async Task<bool> StoreAsync(InboundEvent inbound, Delivery? delivery, QueueJob? job, CancellationToken ct)
    {
        db.InboundEvents.Add(inbound);
        if (delivery is not null) db.Deliveries.Add(delivery);
        if (job is not null) db.QueueJobs.Add(job);
        try
        {
            // One SaveChanges transaction commits the inbox and its work together.
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException)
        {
            // A concurrent webhook may have won the unique event key.
            return await ExistsAsync(inbound.AccountId, inbound.EventKey, ct);
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }
}
