namespace ChatCraft.Domain.Models.Tracking;

public sealed class TrackedLink
{
    public Guid Id { get; private set; }
    public Guid DeliveryId { get; private set; }
    public string TokenHash { get; private set; } = string.Empty;
    public byte[] EncryptedToken { get; private set; } = [];
    public string DestinationUrl { get; private set; } = string.Empty;
    public DateTimeOffset ExpiresAtUtc { get; private set; }

    private TrackedLink() { }
    public TrackedLink(Guid deliveryId, string tokenHash, byte[] encryptedToken, string destinationUrl, DateTimeOffset expiresAtUtc)
    {
        if (deliveryId == Guid.Empty || string.IsNullOrWhiteSpace(tokenHash) || encryptedToken.Length == 0) throw new ArgumentException("Link rastreável inválido.");
        Id = Guid.CreateVersion7(); DeliveryId = deliveryId; TokenHash = tokenHash; EncryptedToken = encryptedToken.ToArray(); DestinationUrl = destinationUrl; ExpiresAtUtc = expiresAtUtc.ToUniversalTime();
    }
}

public sealed class LinkOpen
{
    public Guid Id { get; private set; }
    public Guid TrackedLinkId { get; private set; }
    public DateTimeOffset OpenedAtUtc { get; private set; }
    public string ClientClass { get; private set; } = "origin";
    private LinkOpen() { }
    public LinkOpen(Guid trackedLinkId, DateTimeOffset openedAtUtc, string clientClass = "origin")
    { Id = Guid.CreateVersion7(); TrackedLinkId = trackedLinkId; OpenedAtUtc = openedAtUtc.ToUniversalTime(); ClientClass = clientClass; }
}
