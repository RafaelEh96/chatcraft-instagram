using ChatCraft.Application.Panel;
using ChatCraft.Contracts.Panel;
using ChatCraft.Service.Accounts;
using Microsoft.AspNetCore.Antiforgery;

namespace ChatCraft.Application.Endpoints;

internal static class MembershipEndpoints
{
    public static void MapMembership(this IEndpointRouteBuilder routes)
    {
        foreach (var path in new[] { "/auth/login", "/auth/cadastro" })
        {
            routes.MapGet(path, (HttpContext ctx, IAntiforgery csrf, IConfiguration config) =>
                LoginPage.Render(ctx, csrf, config)).AllowAnonymous();
            routes.MapPost(path, AuthenticateAsync).AllowAnonymous().RequireRateLimiting("operator-login");
        }
    }

    private static async Task<IResult> AuthenticateAsync(HttpContext context, IAntiforgery csrf,
        IConfiguration config, MembershipService service, CancellationToken ct)
    {
        try { await csrf.ValidateRequestAsync(context); }
        catch (AntiforgeryValidationException) { return LoginPage.Render(context, csrf, config, "A página expirou. Tente novamente.", 400); }
        var form = await context.Request.ReadFormAsync(ct);
        var username = form["username"].ToString();
        var password = form["password"].ToString();
        try
        {
            var identity = context.Request.Path == "/auth/cadastro"
                ? await service.RegisterAsync(username, password, form["company"].ToString(), form["invite"].ToString(), ct)
                : await service.LoginAsync(username, password, ct);
            if (identity is null) return LoginPage.Render(context, csrf, config, "Usuário ou senha incorretos. Tente novamente.", 401);
            await CompanySession.IssueAsync(context, identity);
            var panel = config["Frontend:PanelUrl"] ?? "/painel";
            return Results.Redirect(identity.Company.Id == Guid.Empty ? panel.Replace("/painel", "/empresas", StringComparison.Ordinal) : panel);
        }
        catch (MembershipException e) { return LoginPage.Render(context, csrf, config, e.Message, 400); }
    }

    public static void MapCompanies(this RouteGroupBuilder panel)
    {
        var companies = panel.MapGroup("/companies");
        companies.MapGet("", async (CompanySession session, MembershipService service, CancellationToken ct) =>
        {
            var list = await service.ListAsync(session.UserId, ct);
            var team = await service.TeamAsync(session.CompanyId, ct);
            return new CompanyList(session.CompanyId, list.Select(c => new CompanyInfo(c.Id, c.Name, c.IsAdmin)).ToArray(),
                team.Select(m => new MemberInfo(m.Id, m.Username, m.IsAdmin)).ToArray());
        });
        companies.MapPost("/join", async (CompanyRequest request, CompanySession session, MembershipService service, CancellationToken ct) =>
        {
            var company = await service.AddCompanyAsync(session.UserId, request.Name ?? "", request.Code ?? "", null, ct);
            return new IdRequest(company.Id);
        });
        companies.MapPost("/invite", async (CompanySession session, MembershipService service, CancellationToken ct) =>
            new InviteResponse(await service.InviteAsync(session.Current, ct)));
        companies.MapPost("/remove", async (IdRequest request, CompanySession session, MembershipService service, CancellationToken ct) =>
        {
            await service.RemoveAsync(session.Current, request.Id, ct);
            return Results.NoContent();
        });
        companies.MapPost("/select", async (IdRequest request, HttpContext context, CompanySession session, MembershipService service, CancellationToken ct) =>
        {
            var membership = (await service.ListAsync(session.UserId, ct)).SingleOrDefault(c => c.Id == request.Id)
                ?? throw new MembershipException("Você não tem acesso a esta empresa.");
            await CompanySession.IssueAsync(context, new PanelIdentity(session.UserId, context.User.Identity!.Name!,
                membership, context.User.IsInRole("Operator")));
            return Results.NoContent();
        });
    }
}
