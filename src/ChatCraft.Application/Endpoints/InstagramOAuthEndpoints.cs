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
        var group = routes.MapGroup("/integracoes/instagram/oauth").RequireAuthorization();
        group.MapGet("/iniciar", StartAsync);
        group.MapGet("/callback", CallbackAsync);
    }

    private static async Task<IResult> StartAsync(ClaimsPrincipal user, OAuthStateService states, CancellationToken ct)
    {
        var session = user.FindFirstValue("sid");
        if (string.IsNullOrWhiteSpace(session)) return Results.Unauthorized();
        try { return Results.Redirect((await states.StartAsync(session, ct)).AbsoluteUri); }
        catch (InvalidOperationException)
        {
            return Results.Problem("A configuração Unified do Instagram está incompleta.", statusCode: 503);
        }
    }

    private static async Task<IResult> CallbackAsync(HttpContext context, OAuthStateService states,
        InstagramConnectionService connections, CancellationToken ct)
    {
        var query = context.Request.Query;
        var state = query["state"].ToString();
        var session = context.User.FindFirstValue("sid");
        if (string.IsNullOrWhiteSpace(state) || string.IsNullOrWhiteSpace(session))
            return Results.BadRequest("Retorno OAuth inválido.");
        if (!await states.ConsumeAsync(state, session, ct))
            return Results.BadRequest("State OAuth inválido, vencido ou já usado.");
        if (!string.IsNullOrEmpty(query["error"]))
            return Results.Content("A autorização foi cancelada. Volte ao painel e tente novamente.");
        var code = query["code"].ToString();
        if (string.IsNullOrWhiteSpace(code)) return Results.BadRequest("A Meta não retornou o código de autorização.");

        try
        {
            return await connections.ConnectAsync(code, ct) switch
            {
                ConnectionResult.Connected => Results.Content("Conexão confirmada para um perfil, com inscrição do webhook aprovada."),
                ConnectionResult.NoProfiles => Results.Content("Nenhum perfil profissional foi compartilhado com esta configuração Meta."),
                ConnectionResult.MultipleProfiles => Results.Content("Compartilhe exatamente um perfil profissional nesta conexão MVP.", "text/plain", statusCode: 409),
                _ => Results.Problem("Outra conexão foi concluída para esta conta. Recarregue o painel e tente novamente.", statusCode: 409)
            };
        }
        catch (MetaApiException error)
        {
            return Results.Problem($"A Meta recusou uma etapa da conexão (HTTP {error.StatusCode}). A credencial anterior, se houver, continua ativa.", statusCode: 502);
        }
        catch (InvalidOperationException)
        {
            return Results.Problem("Não foi possível concluir a conexão. Confira a configuração e tente novamente.", statusCode: 502);
        }
    }
}
