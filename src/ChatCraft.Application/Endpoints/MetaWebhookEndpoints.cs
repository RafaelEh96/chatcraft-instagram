using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ChatCraft.Infrastructure.Meta;
using ChatCraft.Service.Webhooks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ChatCraft.Application.Endpoints;

internal static class MetaWebhookEndpoints
{
    private const int MaxBytes = 1_048_576;

    internal static void MapMetaWebhooks(this IEndpointRouteBuilder routes)
    {
        const string path = "/webhooks/meta/instagram";
        routes.MapGet(path, Challenge).AllowAnonymous();
        routes.MapPost(path, ReceiveAsync).AllowAnonymous();
    }

    private static IResult Challenge(HttpRequest request, MetaApiOptions options)
    {
        var expected = Encoding.UTF8.GetBytes(options.WebhookVerifyToken);
        var supplied = Encoding.UTF8.GetBytes(request.Query["hub.verify_token"].ToString());
        return request.Query["hub.mode"] == "subscribe" && expected.Length > 0
            && CryptographicOperations.FixedTimeEquals(expected, supplied)
            ? Results.Text(request.Query["hub.challenge"].ToString()) : Results.Unauthorized();
    }

    private static async Task<IResult> ReceiveAsync(HttpRequest request, MetaApiOptions options,
        WebhookIngestionService service, CancellationToken ct)
    {
        if (request.ContentLength > MaxBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        using var body = new MemoryStream();
        var buffer = new byte[16384];
        int count;
        while ((count = await request.Body.ReadAsync(buffer, ct)) > 0)
        {
            if (body.Length + count > MaxBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            body.Write(buffer, 0, count);
        }
        var bytes = body.ToArray();
        if (!WebhookSignatureVerifier.Verify(bytes, request.Headers["X-Hub-Signature-256"], options.AppSecret))
            return Results.Unauthorized();

        IReadOnlyList<MetaInbound> events;
        try { events = MetaWebhookParser.Parse(bytes); }
        catch (JsonException) { return Results.BadRequest(); }
        return await service.ReceiveAsync(events, ct) ? Results.Ok() : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
}
