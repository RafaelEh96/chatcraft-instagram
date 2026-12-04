namespace ChatCraft.Domain.Models.Account;

using System.Security.Cryptography;

public sealed class OAuthState
{
    public Guid Id { get; private set; }
    public byte[] StateHash { get; private set; } = [];
    public string SessionIdHash { get; private set; } = string.Empty;
    public DateTimeOffset ExpiresAtUtc { get; private set; }
    public DateTimeOffset? ConsumedAtUtc { get; private set; }
    private OAuthState() { }
    public OAuthState(byte[] stateHash, string sessionIdHash, DateTimeOffset expiresAtUtc)
    { if (stateHash.Length != 32 || string.IsNullOrWhiteSpace(sessionIdHash)) throw new ArgumentException("State OAuth inválido."); Id = Guid.CreateVersion7(); StateHash = stateHash; SessionIdHash = sessionIdHash; ExpiresAtUtc = expiresAtUtc.ToUniversalTime(); }
    public bool TryConsume(string sessionIdHash, DateTimeOffset nowUtc)
    { if (ConsumedAtUtc is not null || ExpiresAtUtc <= nowUtc.ToUniversalTime() || !CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(SessionIdHash), System.Text.Encoding.UTF8.GetBytes(sessionIdHash))) return false; ConsumedAtUtc = nowUtc.ToUniversalTime(); return true; }
}
