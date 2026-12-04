namespace ChatCraft.Domain.Models.Delivery;

public sealed class Contact
{
    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public string Igsid { get; private set; } = string.Empty;
    public DateTimeOffset FirstSeenAtUtc { get; private set; }
    public DateTimeOffset LastInteractionAtUtc { get; private set; }

    private Contact() { }
    public Contact(Guid accountId, string igsid, DateTimeOffset nowUtc)
    {
        if (accountId == Guid.Empty || string.IsNullOrWhiteSpace(igsid)) throw new ArgumentException("Conta e IGSID são obrigatórios.");
        Id = Guid.CreateVersion7(); AccountId = accountId; Igsid = igsid; FirstSeenAtUtc = nowUtc.ToUniversalTime(); LastInteractionAtUtc = nowUtc.ToUniversalTime();
    }

    public void MarkInteraction(DateTimeOffset atUtc)
    {
        var value = atUtc.ToUniversalTime();
        if (value > LastInteractionAtUtc) LastInteractionAtUtc = value;
    }
}
