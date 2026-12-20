using ChatCraft.Domain.Models.Account;
using ChatCraft.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ChatCraft.Repository.Accounts;

public sealed record Membership(Guid Id, string Name, bool IsAdmin);
public sealed record TeamMember(Guid Id, string Username, bool IsAdmin);

public interface IMembershipRepository
{
    Task<PanelUser?> FindAsync(string normalized, CancellationToken ct);
    Task<List<Membership>> ListAsync(Guid userId, CancellationToken ct);
    Task<List<TeamMember>> TeamAsync(Guid companyId, CancellationToken ct);
    Task<bool> AddAsync(PanelUser? user, Company? company, CompanyMember member, CompanyInvite? invite, CancellationToken ct);
    Task<CompanyInvite?> FindInviteAsync(string hash, DateTimeOffset now, CancellationToken ct);
    Task IssueAsync(CompanyInvite invite, CancellationToken ct);
    Task<bool> RemoveAsync(Guid companyId, Guid memberId, CancellationToken ct);
}

public sealed class MembershipRepository(ChatCraftContext db) : IMembershipRepository
{
    public Task<PanelUser?> FindAsync(string normalized, CancellationToken ct) =>
        db.PanelUsers.AsNoTracking().SingleOrDefaultAsync(u => u.NormalizedUsername == normalized, ct);

    public Task<List<Membership>> ListAsync(Guid userId, CancellationToken ct) =>
        (from member in db.CompanyMembers
         join company in db.Companies on member.CompanyId equals company.Id
         where member.UserId == userId
         orderby member.IsAdmin descending, company.Id
         select new Membership(company.Id, company.Name, member.IsAdmin)).ToListAsync(ct);

    public Task<List<TeamMember>> TeamAsync(Guid companyId, CancellationToken ct) =>
        (from member in db.CompanyMembers
         join user in db.PanelUsers on member.UserId equals user.Id
         where member.CompanyId == companyId
         orderby member.IsAdmin descending, user.Username
         select new TeamMember(user.Id, user.Username, member.IsAdmin)).ToListAsync(ct);

    public Task<CompanyInvite?> FindInviteAsync(string hash, DateTimeOffset now, CancellationToken ct) =>
        db.CompanyInvites.SingleOrDefaultAsync(x => x.TokenHash == hash && x.ExpiresAtUtc > now, ct);

    public async Task<bool> AddAsync(PanelUser? user, Company? company, CompanyMember member,
        CompanyInvite? invite, CancellationToken ct)
    {
        if (user != null) db.PanelUsers.Add(user);
        if (company != null) db.Companies.Add(company);
        db.CompanyMembers.Add(member);
        // Consume the invitation and insert the membership in the same transaction.
        if (invite != null) db.CompanyInvites.Remove(invite);
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException) { return false; }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return false;
        }
    }

    public async Task IssueAsync(CompanyInvite invite, CancellationToken ct)
    {
        db.CompanyInvites.Add(invite);
        await db.SaveChangesAsync(ct);
    }

    public async Task<bool> RemoveAsync(Guid companyId, Guid memberId, CancellationToken ct) =>
        await db.CompanyMembers.Where(m => m.CompanyId == companyId && m.UserId == memberId && !m.IsAdmin)
            .ExecuteDeleteAsync(ct) == 1;
}
