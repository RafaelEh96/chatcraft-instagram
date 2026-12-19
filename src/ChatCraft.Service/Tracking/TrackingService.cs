using ChatCraft.Infrastructure.Meta;
using ChatCraft.Repository.Tracking;

namespace ChatCraft.Service.Tracking;

public sealed class TrackingService(ITrackingRepository repository, TimeProvider clock)
{
    public async Task<Uri?> ResolveAsync(string token, string userAgent, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var link = await repository.FindActiveAsync(TrackingTokenService.Hash(token), now, ct);
        if (link is null || !Uri.TryCreate(link.DestinationUrl, UriKind.Absolute, out var destination)
            || destination.Scheme != Uri.UriSchemeHttps) return null;

        if (IsPreview(userAgent) || await repository.RecordOpenAsync(link, ct)) return destination;
        return null;
    }

    private static bool IsPreview(string userAgent) =>
        userAgent.Contains("facebookexternalhit", StringComparison.OrdinalIgnoreCase)
        || userAgent.Contains("Facebot", StringComparison.OrdinalIgnoreCase)
        || userAgent.Contains("meta-externalagent", StringComparison.OrdinalIgnoreCase)
        || userAgent.Contains("preview", StringComparison.OrdinalIgnoreCase);
}
