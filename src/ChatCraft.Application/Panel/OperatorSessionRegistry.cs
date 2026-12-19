using System.Collections.Concurrent;

namespace ChatCraft.Application.Panel;

public sealed class OperatorSessionRegistry(TimeProvider clock)
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> sessions = new(StringComparer.Ordinal);

    public void Register(string sid, DateTimeOffset expiresAtUtc)
    {
        if (string.IsNullOrWhiteSpace(sid)) throw new ArgumentException("O identificador de sessão é obrigatório.", nameof(sid));
        var expiration = expiresAtUtc.ToUniversalTime();
        if (expiration <= clock.GetUtcNow()) throw new ArgumentOutOfRangeException(nameof(expiresAtUtc));
        sessions[sid] = expiration;
    }

    public bool IsActive(string sid)
    {
        if (string.IsNullOrWhiteSpace(sid) || !sessions.TryGetValue(sid, out var expiresAtUtc)) return false;
        if (expiresAtUtc > clock.GetUtcNow()) return true;
        sessions.TryRemove(sid, out _);
        return false;
    }

    public void Revoke(string sid)
    {
        if (!string.IsNullOrWhiteSpace(sid)) sessions.TryRemove(sid, out _);
    }
}
