namespace ChatCraft.Domain.Models.Account;

public sealed class CompanyMember(Guid companyId, Guid userId, bool isAdmin)
{
    public Guid CompanyId { get; private set; } = companyId;
    public Guid UserId { get; private set; } = userId;
    public bool IsAdmin { get; private set; } = isAdmin;
}
