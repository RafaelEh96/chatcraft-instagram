using ChatCraft.Domain.Models.Account;
using ChatCraft.Domain.Models.Automation;
using ChatCraft.Domain.Models.Delivery;
using ChatCraft.Domain.Models.Event;
using ChatCraft.Domain.Models.Job;
using ChatCraft.Domain.Models.Tracking;
using ChatCraft.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ChatCraft.Repository;

public sealed class DeliveryRepository(ChatCraftContext db) : IDeliveryRepository
{
    private sealed class Transaction(IDbContextTransaction transaction) : IDeliveryTransaction
    {
        public Task CommitAsync(CancellationToken ct) => transaction.CommitAsync(ct);
        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }

    public async Task<IDeliveryTransaction> BeginTransactionAsync(CancellationToken ct) =>
        new Transaction(await db.Database.BeginTransactionAsync(ct));

    public async Task<Delivery?> LockAsync(Guid accountId, Guid deliveryId, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("O bloqueio da entrega exige uma transação ativa.");

        var rows = await db.Deliveries.FromSql($"""
            SELECT * FROM deliveries WHERE id = {deliveryId} AND account_id = {accountId} FOR UPDATE
            """).ToListAsync(ct);
        return rows.SingleOrDefault();
    }

    public Task<Delivery?> FindAsync(Guid accountId, Guid deliveryId, CancellationToken ct) =>
        db.Deliveries.Include(x => x.Contact).SingleOrDefaultAsync(x => x.Id == deliveryId && x.AccountId == accountId, ct);

    public Task<AutomationRevision?> FindRevisionAsync(Delivery delivery, CancellationToken ct) =>
        db.AutomationRevisions.AsNoTracking().SingleOrDefaultAsync(x => x.AccountId == delivery.AccountId
            && x.RuleId == delivery.RuleId && x.Revision == delivery.RuleRevision, ct);

    public Task<InteractionReceived?> FindInteractionAsync(Guid accountId, Guid eventId, CancellationToken ct) =>
        db.InboundEvents.OfType<InteractionReceived>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == eventId && x.AccountId == accountId, ct);

    public async Task<IReadOnlyList<Delivery>> FindCandidatesAsync(Guid accountId, string sender, CancellationToken ct) =>
        await db.Deliveries.AsNoTracking().Where(x => x.AccountId == accountId && x.ExpectedIgsid == sender
            && (x.Status == DeliveryStatus.AwaitingInteraction || x.Status == DeliveryStatus.AwaitingFollow)
            && x.InitialMessageAcceptedAtUtc != null).Take(2).ToListAsync(ct);

    public Task<Contact?> FindContactAsync(Guid accountId, string igsid, CancellationToken ct) =>
        db.Contacts.SingleOrDefaultAsync(x => x.AccountId == accountId && x.Igsid == igsid, ct);

    public Task<Contact?> FindContactAsync(Guid accountId, Guid contactId, CancellationToken ct) =>
        db.Contacts.SingleOrDefaultAsync(x => x.AccountId == accountId && x.Id == contactId, ct);

    public Task<InstagramAccount?> FindAccountAsync(Guid accountId, CancellationToken ct) =>
        db.InstagramAccounts.Include(x => x.Credentials).SingleOrDefaultAsync(x => x.Id == accountId, ct);

    public Task<TrackedLink?> FindLinkAsync(Guid deliveryId, CancellationToken ct) =>
        db.TrackedLinks.SingleOrDefaultAsync(x => x.DeliveryId == deliveryId, ct);

    public void AddContact(Contact contact) => db.Contacts.Add(contact);
    public void AddLink(TrackedLink link) => db.TrackedLinks.Add(link);
    public void AddAttempt(JobAttempt attempt) => db.JobAttempts.Add(attempt);
    public void Enqueue(QueueJob job) => db.QueueJobs.Add(job);

    public async Task SaveChangesAsync(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException error) { throw new DeliveryConcurrencyException(error); }
    }

    public async Task<bool> TrySaveCredentialRevocationAsync(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); return true; }
        catch (DbUpdateConcurrencyException error) when (error.Entries.All(e => e.Entity is InstagramAccount or InstagramCredential))
        {
            foreach (var entry in db.ChangeTracker.Entries().Where(e => e.Entity is InstagramAccount or InstagramCredential).ToList())
                entry.State = EntityState.Detached;
            return false;
        }
        catch (DbUpdateConcurrencyException error) { throw new DeliveryConcurrencyException(error); }
    }
}
