using ChatCraft.Domain.Models.Account;
using ChatCraft.Domain.Models.Automation;
using ChatCraft.Domain.Models.Delivery;
using ChatCraft.Domain.Models.Event;
using ChatCraft.Domain.Models.Job;
using ChatCraft.Domain.Models.Tracking;

namespace ChatCraft.Repository;

public interface IJobStore
{
    Task<LeasedJob?> ReserveNextAsync(DateTimeOffset nowUtc, TimeSpan leaseDuration, CancellationToken cancellationToken);
}

public interface IDeliveryTransaction : IAsyncDisposable
{
    Task CommitAsync(CancellationToken ct);
}

public sealed class DeliveryConcurrencyException(Exception inner)
    : Exception("A reserva ou a entrega foi modificada durante o processamento.", inner);

public interface IDeliveryRepository
{
    Task<IDeliveryTransaction> BeginTransactionAsync(CancellationToken ct);
    Task<Delivery?> LockAsync(Guid accountId, Guid deliveryId, CancellationToken ct);
    Task<Delivery?> FindAsync(Guid accountId, Guid deliveryId, CancellationToken ct);
    Task<AutomationRevision?> FindRevisionAsync(Delivery delivery, CancellationToken ct);
    Task<InteractionReceived?> FindInteractionAsync(Guid accountId, Guid eventId, CancellationToken ct);
    Task<IReadOnlyList<Delivery>> FindCandidatesAsync(Guid accountId, string sender, CancellationToken ct);
    Task<Contact?> FindContactAsync(Guid accountId, string igsid, CancellationToken ct);
    Task<Contact?> FindContactAsync(Guid accountId, Guid contactId, CancellationToken ct);
    Task<InstagramAccount?> FindAccountAsync(Guid accountId, CancellationToken ct);
    Task<TrackedLink?> FindLinkAsync(Guid deliveryId, CancellationToken ct);
    void AddContact(Contact contact);
    void AddLink(TrackedLink link);
    void AddAttempt(JobAttempt attempt);
    void Enqueue(QueueJob job);
    Task SaveChangesAsync(CancellationToken ct);
    Task<bool> TrySaveCredentialRevocationAsync(CancellationToken ct);
}
