using ChatCraft.Domain.Enums;
using ChatCraft.Domain.Models.Account;
using ChatCraft.Domain.Models.Automation;
using ChatCraft.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace ChatCraft.Repository.Panel;

public sealed record AccountSummary(Guid Id, string MetaAccountId, EConnectionStatus Status, bool HasUsableCredential);

public interface IAutomationRepository
{
    Task<List<AccountSummary>> ListAccountsAsync(DateTimeOffset now, CancellationToken ct);
    Task<List<AutomationRule>> ListRulesAsync(CancellationToken ct);
    Task<InstagramAccount?> FindAccountAsync(Guid id, CancellationToken ct);
    Task<bool> AccountExistsAsync(Guid id, CancellationToken ct);
    Task<AutomationRule?> FindRuleAsync(Guid accountId, Guid ruleId, CancellationToken ct);
    void Add(AutomationRule rule);
    Task<bool> TrySaveAsync(CancellationToken ct);
}

public sealed class AutomationRepository(ChatCraftContext db, IPanelOwner owner) : IAutomationRepository
{
    private IQueryable<InstagramAccount> Accounts =>
        db.InstagramAccounts.Where(account => account.CompanyId == owner.CompanyId);

    private IQueryable<AutomationRule> Rules =>
        db.AutomationRules.Where(rule => Accounts.Any(account => account.Id == rule.AccountId));

    public Task<List<AccountSummary>> ListAccountsAsync(DateTimeOffset now, CancellationToken ct) =>
        Accounts.AsNoTracking().OrderBy(x => x.MetaAccountId)
            .Select(x => new AccountSummary(x.Id, x.MetaAccountId, x.Status,
                x.Credentials.Any(c => c.Id == x.ActiveCredentialId && c.Status == ECredentialStatus.Active
                    && (c.ExpiresAtUtc == null || c.ExpiresAtUtc > now))))
            .ToListAsync(ct);

    public Task<List<AutomationRule>> ListRulesAsync(CancellationToken ct) =>
        Rules.AsNoTracking().Include(x => x.Revisions).OrderBy(x => x.CreatedAtUtc).ToListAsync(ct);

    public Task<InstagramAccount?> FindAccountAsync(Guid id, CancellationToken ct) =>
        Accounts.AsNoTracking().Include(x => x.Credentials).SingleOrDefaultAsync(x => x.Id == id, ct);

    public Task<bool> AccountExistsAsync(Guid id, CancellationToken ct) =>
        Accounts.AnyAsync(x => x.Id == id, ct);

    public Task<AutomationRule?> FindRuleAsync(Guid accountId, Guid ruleId, CancellationToken ct) =>
        Rules.Include(x => x.Revisions)
            .SingleOrDefaultAsync(x => x.Id == ruleId && x.AccountId == accountId, ct);

    public void Add(AutomationRule rule) => db.AutomationRules.Add(rule);

    public async Task<bool> TrySaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException)
        {
            return false;
        }
    }
}
