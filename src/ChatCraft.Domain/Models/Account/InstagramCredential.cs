using ChatCraft.Domain.Enums;

namespace ChatCraft.Domain.Models.Account;

public class InstagramCredential
{
    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public InstagramAccount InstagramAccount { get; private set; } = null!;
    public byte[] Ciphertext { get; private set; } = [];
    public ETokenKind TokenKind { get; private set; }
    public DateTimeOffset? ExpiresAtUtc { get; private set; }
    public ECredentialStatus Status { get; private set; }

    public InstagramCredential()
    {
        
    }

    public InstagramCredential(Guid accountId,
        byte[] ciphertext,
        ETokenKind tokenKind,
        DateTimeOffset? expiresAtUtc,
        ECredentialStatus status)
    {
        Id = Guid.CreateVersion7();
        AccountId = accountId;
        Ciphertext = ciphertext;
        TokenKind = tokenKind;
        ExpiresAtUtc = expiresAtUtc;
        Status = status;
    }


    public bool IsUsableAt(DateTimeOffset nowUtc)
    {
        return Status == ECredentialStatus.Active && (ExpiresAtUtc is null || ExpiresAtUtc > nowUtc);
    }

    public void Activate() => Status = ECredentialStatus.Active;
    public void Revoke()
    {
        Status = ECredentialStatus.Inactive;
    }
}
