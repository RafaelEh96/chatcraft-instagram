using ChatCraft.Domain.Enums;
using ChatCraft.Domain.Models.Account;
using ChatCraft.Infrastructure.Meta;
using ChatCraft.Repository.Accounts;
using ChatCraft.Repository.Panel;

namespace ChatCraft.Service.Accounts;

public enum ConnectionResult { Connected, NoProfiles, MultipleProfiles, Conflict, OwnedByAnother }

public sealed class InstagramConnectionService(IInstagramConnectionRepository repository,
    IMetaInstagramClient meta, ICredentialProtector protector, IPanelOwner owner)
{
    public async Task<ConnectionResult> ConnectAsync(string code, CancellationToken ct)
    {
        var access = await meta.ExchangeCodeAsync(code, ct);
        var businessId = await meta.GetClientBusinessIdAsync(access.Token, ct);
        var assets = await meta.GetAssignedInstagramAccountsAsync(access.Token, ct);
        if (assets.Count == 0) return ConnectionResult.NoProfiles;
        if (assets.Count != 1) return ConnectionResult.MultipleProfiles;

        var companyId = owner.CompanyId;
        var account = await repository.FindAccountAsync(assets[0].Id, ct)
            ?? new InstagramAccount(assets[0].Id, businessId, EConnectionStatus.Pending, 1, null, [], companyId);
        if (account.CompanyId != companyId) return ConnectionResult.OwnedByAnother;
        var credential = new InstagramCredential(account.Id, protector.Protect(access.Token),
            ETokenKind.System, access.ExpiresAtUtc, ECredentialStatus.Inactive);
        account.AddCredential(credential);
        if (!await repository.SaveCredentialAsync(account, credential, ct)) return ConnectionResult.Conflict;

        // Keep the previous credential active until Meta confirms the subscription.
        await meta.SubscribeAccountAsync(account.MetaAccountId, access.Token, ct);
        account.MarkOperational(credential.Id);
        return await repository.TrySaveAsync(ct) ? ConnectionResult.Connected : ConnectionResult.Conflict;
    }
}
