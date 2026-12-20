namespace ChatCraft.Domain.Models.Account;

public sealed class CompanyInvite(Guid companyId, string tokenHash, DateTimeOffset expiresAtUtc)
{
    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public Guid CompanyId { get; private set; } = companyId;
    public string TokenHash { get; private set; } = tokenHash;
    public DateTimeOffset ExpiresAtUtc { get; private set; } = expiresAtUtc;
}
