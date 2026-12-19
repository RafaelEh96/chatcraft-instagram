using ChatCraft.Domain.Models.Tracking;
using ChatCraft.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace ChatCraft.Repository.Tracking;

public interface ITrackingRepository
{
    Task<TrackedLink?> FindActiveAsync(string hash, DateTimeOffset now, CancellationToken ct);
    Task<bool> RecordOpenAsync(TrackedLink link, CancellationToken ct);
}

public sealed class TrackingRepository(ChatCraftContext db, TimeProvider clock) : ITrackingRepository
{
    public Task<TrackedLink?> FindActiveAsync(string hash, DateTimeOffset now, CancellationToken ct) =>
        db.TrackedLinks.AsNoTracking().SingleOrDefaultAsync(x => x.TokenHash == hash && x.ExpiresAtUtc > now, ct);

    public async Task<bool> RecordOpenAsync(TrackedLink link, CancellationToken ct)
    {
        // Serialize the first open with the reminder decision on the same delivery.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var rows = await db.Deliveries.FromSql(
            $"SELECT * FROM deliveries WHERE id = {link.DeliveryId} FOR UPDATE").ToListAsync(ct);
        var delivery = rows.SingleOrDefault();
        if (delivery is null) return false;
        var now = clock.GetUtcNow();
        delivery.RecordOpen(now);
        db.LinkOpens.Add(new LinkOpen(link.Id, now));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }
}
