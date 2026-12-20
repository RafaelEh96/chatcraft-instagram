using System.Security.Claims;
using ChatCraft.Infrastructure.Meta;
using ChatCraft.Service.Accounts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ChatCraft.Application.Endpoints;

internal static class InstagramOAuthEndpoints
{
    internal static void MapInstagramOAuth(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/integracoes/instagram/oauth")
            .RequireAuthorization(policy => policy.RequireRole("Admin"));
        group.MapGet("/iniciar", StartAsync);
        group.MapGet("/callback", CallbackAsync);
    }

    private static IResult Panel(IConfiguration configuration, string result) =>
        Results.Redirect((configuration["Frontend:PanelUrl"] ?? "/painel") + "?meta=" + result);

    private static async Task<IResult> StartAsync(ClaimsPrincipal user, OAuthStateService states,
        IConfiguration config, MetaApiOptions options, CancellationToken ct)
    {
        var session = user.FindFirstValue("sid");
        if (string.IsNullOrWhiteSpace(session)) return Results.Unauthorized();
        if (!options.CanConnect) return Panel(config, "indisponivel");
        return Results.Redirect((await states.StartAsync(session, ct)).AbsoluteUri);
    }

    private static async Task<IResult> CallbackAsync(HttpContext context, OAuthStateService states,
        InstagramConnectionService connections, IConfiguration config, CancellationToken ct)
    {
        var query = context.Request.Query;
        var state = query["state"].ToString();
        var session = context.User.FindFirstValue("sid");
        if (string.IsNullOrWhiteSpace(state) || string.IsNullOrWhiteSpace(session)
            || !await states.ConsumeAsync(state, session, ct)) return Panel(config, "expirado");
        if (!string.IsNullOrEmpty(query["error"])) return Panel(config, "cancelado");
        var code = query["code"].ToString();
        if (string.IsNullOrWhiteSpace(code)) return Panel(config, "falha");

        try
        {
            var result = await connections.ConnectAsync(code, ct);
            return Panel(config, result switch
            {
                ConnectionResult.Connected => "conectado",
                ConnectionResult.NoProfiles => "nenhum",
                ConnectionResult.MultipleProfiles => "varios",
                ConnectionResult.OwnedByAnother or ConnectionResult.Conflict => "ocupado",
                _ => "falha"
            });
        }
        catch (Exception error) when (error is MetaApiException or InvalidOperationException or HttpRequestException
            || error is OperationCanceledException && !ct.IsCancellationRequested)
        {
            return Panel(config, "falha");
        }
    }
}
