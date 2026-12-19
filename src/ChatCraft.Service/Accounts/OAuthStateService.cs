using System.Security.Cryptography;
using System.Text;
using ChatCraft.Domain.Models.Account;
using ChatCraft.Infrastructure.Meta;
using ChatCraft.Repository.Accounts;

namespace ChatCraft.Service.Accounts;

public sealed class OAuthStateService(IInstagramConnectionRepository repository, MetaApiOptions options, TimeProvider clock)
{
    public async Task<Uri> StartAsync(string sessionId, CancellationToken ct)
    {
        var state = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var uri = options.CreateOAuthUri(state);
        await repository.SaveStateAsync(new OAuthState(Hash(state), Convert.ToHexString(Hash(sessionId)),
            clock.GetUtcNow().AddMinutes(10)), ct);
        return uri;
    }

    public async Task<bool> ConsumeAsync(string state, string sessionId, CancellationToken ct)
    {
        var stored = await repository.FindStateAsync(Hash(state), ct);
        return stored is not null && stored.TryConsume(Convert.ToHexString(Hash(sessionId)), clock.GetUtcNow())
            && await repository.TrySaveAsync(ct);
    }

    private static byte[] Hash(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));
}
