using ChatCraft.Service;
using ChatCraft.Service.Tracking;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ChatCraft.Application.Endpoints;

public static class ChatCraftEndpoints
{
    public static void MapChatCraftApi(this IEndpointRouteBuilder routes)
    {
        routes.MapInstagramOAuth();
        routes.MapMetaWebhooks();
        routes.MapGet("/health/live", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
        routes.MapGet("/health/ready", async (OperationsService operations, CancellationToken ct) =>
            await operations.IsReadyAsync(ct) ? Results.Ok(new { status = "ready" }) : Results.StatusCode(503))
            .AllowAnonymous();
        routes.MapGet("/metrics", async (OperationsService operations, CancellationToken ct) =>
        {
            var counts = await operations.CountAsync(ct);
            return Results.Ok(new { queued_jobs = counts.Queued, uncertain_jobs = counts.Uncertain,
                operational_accounts = counts.OperationalAccounts });
        }).RequireAuthorization(policy => policy.RequireRole("Operator"));
        routes.MapGet("/r/{token}", async (string token, HttpRequest request, TrackingService service, CancellationToken ct) =>
        {
            if (HttpMethods.IsHead(request.Method)) return Results.StatusCode(StatusCodes.Status405MethodNotAllowed);
            var destination = await service.ResolveAsync(token, request.Headers.UserAgent.ToString(), ct);
            return destination is null ? Results.NotFound() : Results.Redirect(destination.AbsoluteUri);
        }).AllowAnonymous();
    }
}
