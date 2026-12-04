namespace ChatCraft.Infrastructure.Meta;

public interface IMetaInstagramClient
{
    Task<MetaAccessToken> ExchangeCodeAsync(string code, CancellationToken cancellationToken);
    Task<string> GetClientBusinessIdAsync(string token, CancellationToken cancellationToken);
    Task<IReadOnlyList<MetaInstagramAsset>> GetAssignedInstagramAccountsAsync(string token, CancellationToken cancellationToken);
    Task SubscribeAccountAsync(string accountId, string token, CancellationToken cancellationToken);
    Task<string> SendPrivateReplyAsync(string accountId, string commentId, string text, string token, CancellationToken cancellationToken);
    Task<string> SendTextMessageAsync(string accountId, string recipientIgsid, string text, string token, CancellationToken cancellationToken);
    Task<DateTimeOffset?> GetCommentCreatedAtAsync(string commentId, string token, CancellationToken cancellationToken);
    Task<MetaFollowerStatus> GetFollowerStatusAsync(string igsid, string token, CancellationToken cancellationToken);
}

public enum MetaFollowerStatus { Following, NotFollowing, Unavailable }
public sealed record MetaAccessToken(string Token, DateTimeOffset? ExpiresAtUtc);
public sealed record MetaInstagramAsset(string Id, string Username);
