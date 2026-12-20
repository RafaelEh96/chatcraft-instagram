using System.Security.Claims;
using System.Security.Cryptography;
using ChatCraft.Repository.Accounts;
using ChatCraft.Repository.Panel;
using ChatCraft.Service.Accounts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.WebUtilities;

namespace ChatCraft.Application.Panel;

internal sealed class CompanySession(IHttpContextAccessor accessor) : IPanelOwner
{
    private ClaimsPrincipal Principal => accessor.HttpContext?.User ?? throw new UnauthorizedAccessException();
    public Guid CompanyId => ReadId(Principal, "company");
    public Guid UserId => ReadId(Principal, ClaimTypes.NameIdentifier);
    public Membership Current => new(CompanyId, Principal.FindFirstValue("companyName") ?? "", Principal.IsInRole("Admin"));

    private static Guid ReadId(ClaimsPrincipal principal, string key) =>
        Guid.TryParse(principal.FindFirstValue(key), out var id) ? id : throw new UnauthorizedAccessException();

    public static async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var user = context.Principal;
        var services = context.HttpContext.RequestServices;
        if (user?.FindFirstValue("sid") is string sid && services.GetRequiredService<OperatorSessionRegistry>().IsActive(sid)
            && Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
            && Guid.TryParse(user.FindFirstValue("company"), out var companyId))
        {
            var companies = await services.GetRequiredService<MembershipService>().ListAsync(userId, context.HttpContext.RequestAborted);
            if (companyId == Guid.Empty && !user.IsInRole("Admin")) return;
            if (companies.Any(c => c.Id == companyId && c.IsAdmin == user.IsInRole("Admin"))) return;
        }
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync();
    }

    public static async Task IssueAsync(HttpContext context, PanelIdentity identity)
    {
        var sessions = context.RequestServices.GetRequiredService<OperatorSessionRegistry>();
        if (context.User.FindFirstValue("sid") is string previous) sessions.Revoke(previous);
        var sid = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var claims = new ClaimsIdentity(CookieAuthenticationDefaults.AuthenticationScheme);
        claims.AddClaim(new(ClaimTypes.Name, identity.Username));
        claims.AddClaim(new(ClaimTypes.NameIdentifier, identity.UserId.ToString()));
        claims.AddClaim(new("company", identity.Company.Id.ToString()));
        claims.AddClaim(new("companyName", identity.Company.Name));
        claims.AddClaim(new("sid", sid));
        if (identity.Company.IsAdmin) claims.AddClaim(new(ClaimTypes.Role, "Admin"));
        if (identity.IsOperator) claims.AddClaim(new(ClaimTypes.Role, "Operator"));
        sessions.Register(sid, DateTimeOffset.UtcNow.AddHours(8));
        await context.SignInAsync(new ClaimsPrincipal(claims));
    }
}
