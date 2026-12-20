using ChatCraft.Domain.Enums;

namespace ChatCraft.Domain.Models.Account;

public class InstagramAccount
{
    private readonly List<InstagramCredential> _credentials = [];
    public Guid Id { get; private set; }
    public Guid CompanyId { get; private set; } = Company.LegacyId;
    public string MetaAccountId { get; private set; } = string.Empty;
    public string BusinessId { get; private set; } = string.Empty;
    public EConnectionStatus Status { get; private set; }
    public long Version { get; private set; }
    public Guid? ActiveCredentialId { get; private set; }
    public IReadOnlyCollection<InstagramCredential> Credentials => _credentials.AsReadOnly();

    public InstagramAccount()
    {

    }

    public InstagramAccount(
        string metaAccountId,
        string businessId,
        EConnectionStatus status,
        long version,
        Guid? activeCredentialId,
        IEnumerable<InstagramCredential> credentials,
        Guid? companyId = null)
    {
        Id = Guid.CreateVersion7();
        CompanyId = companyId ?? Company.LegacyId;
        MetaAccountId = metaAccountId;
        BusinessId = businessId;
        Status = status;
        Version = version;
        ActiveCredentialId = activeCredentialId;
        _credentials.AddRange(credentials);
    }

    public void AddCredential(InstagramCredential credential)
    {
        if (credential.AccountId != Id) throw new ArgumentException("A credencial deve pertencer à conta.", nameof(credential));
        _credentials.Add(credential);
    }

    public void MarkOperational(Guid credentialId)
    {
        var credential = _credentials.SingleOrDefault(x => x.Id == credentialId) ?? throw new ArgumentException("Credencial não pertence à conta.", nameof(credentialId));
        foreach (var previous in _credentials.Where(x => x.Id != credentialId)) previous.Revoke();
        credential.Activate();
        Status = EConnectionStatus.Operational;
        ActiveCredentialId = credentialId;
        Version++;
    }

    public void RequireReconnect()
    {
        Status = EConnectionStatus.Pending;
        ActiveCredentialId = null;
        Version++;
    }
}
