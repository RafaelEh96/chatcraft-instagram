using ChatCraft.Domain.Models.Account;
using ChatCraft.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ChatCraft.Repository.Accounts;

public interface IInstagramConnectionRepository
{
    Task SaveStateAsync(OAuthState state, CancellationToken ct);
    Task<OAuthState?> FindStateAsync(byte[] hash, CancellationToken ct);
    Task<InstagramAccount?> FindAccountAsync(string metaId, CancellationToken ct);
    Task<bool> SaveCredentialAsync(InstagramAccount account, InstagramCredential credential, CancellationToken ct);
    Task<bool> TrySaveAsync(CancellationToken ct);
}

public sealed class InstagramConnectionRepository(ChatCraftContext db) : IInstagramConnectionRepository
{
    public async Task SaveStateAsync(OAuthState state, CancellationToken ct)
    {
        db.OAuthStates.Add(state);
        await db.SaveChangesAsync(ct);
    }

    public Task<OAuthState?> FindStateAsync(byte[] hash, CancellationToken ct) =>
        db.OAuthStates.SingleOrDefaultAsync(x => x.StateHash == hash, ct);

    public Task<InstagramAccount?> FindAccountAsync(string metaId, CancellationToken ct) =>
        db.InstagramAccounts.Include(x => x.Credentials).SingleOrDefaultAsync(x => x.MetaAccountId == metaId, ct);

    public Task<bool> SaveCredentialAsync(InstagramAccount account, InstagramCredential credential, CancellationToken ct)
    {
        if (db.Entry(account).State == EntityState.Detached) db.InstagramAccounts.Add(account);
        db.InstagramCredentials.Add(credential);
        return TrySaveAsync(ct);
    }

    public async Task<bool> TrySaveAsync(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); return true; }
        catch (DbUpdateConcurrencyException) { return false; }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return false;
        }
    }
}
