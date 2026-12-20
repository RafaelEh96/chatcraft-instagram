using ChatCraft.Application.Endpoints;
using ChatCraft.Service.Accounts;
using ChatCraft.Contracts.Panel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ChatCraft.Application.Panel;

public static class PanelEndpoints
{
    public static void MapPanelApi(this IEndpointRouteBuilder routes)
    {
        var panel = routes.MapGroup("/api/panel").RequireAuthorization();
        panel.AddEndpointFilter(async (context, next) =>
        {
            var request = context.HttpContext.Request;
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            if (HttpMethods.IsPost(request.Method) && request.Headers["X-ChatCraft"] != "1")
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            try
            {
                return await next(context);
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Unauthorized();
            }
            catch (MembershipException error)
            {
                return Results.BadRequest(new PanelError(error.Message));
            }
            catch (PanelOperationException error)
            {
                return Results.BadRequest(new PanelError(error.Message));
            }
        });

        panel.MapCompanies();
        panel.MapGet("/features", (CompanySession session, PanelFeatures features) =>
            features with { CompanyName = session.Current.Name, IsAdmin = session.Current.IsAdmin });
        panel.MapGet("/accounts", (AutomationPanelBff api, CancellationToken ct) => api.GetAccountsAsync(ct));
        panel.MapGet("/rules", (AutomationPanelBff api, CancellationToken ct) => api.GetRulesAsync(ct));
        panel.MapGet("/media/{accountId:guid}", (Guid accountId, AutomationPanelBff api, CancellationToken ct) =>
            api.GetMediaAsync(accountId, ct));
        panel.MapPost("/rules", SaveAsync);
        panel.MapPost("/rules/pause", SetPausedAsync);
    }

    private static async Task<IResult> SaveAsync(AutomationEditModel? model, AutomationPanelBff api, CancellationToken ct)
    {
        if (model is null || model.Name is null || model.Keywords is null || model.MediaIds is null
            || model.InitialMessage is null || model.InitialButtonText is null || model.FollowPrompt is null
            || model.DeliveryMessage is null || model.DestinationUrl is null || model.ReminderMessage is null)
            return Results.BadRequest(new PanelError("Informe todos os campos da automação."));
        return Results.Ok(await api.SaveAsync(model, ct));
    }

    private static async Task<IResult> SetPausedAsync(PauseRuleRequest? request, AutomationPanelBff api, CancellationToken ct)
    {
        if (request is null) return Results.BadRequest(new PanelError("Informe a regra e o estado desejado."));
        await api.SetPausedAsync(request.AccountId, request.RuleId, request.Paused, ct);
        return Results.NoContent();
    }
}
