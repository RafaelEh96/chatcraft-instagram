using System.Security.Claims;
using ChatCraft.Domain.Models.Account;
using ChatCraft.Repository.Accounts;
using ChatCraft.Repository.Panel;
using ChatCraft.Service.Accounts;
using Microsoft.AspNetCore.Identity;
using System.Net;
using ChatCraft.Application;
using ChatCraft.Application.Endpoints;
using ChatCraft.Application.Panel;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Warning);
builder.Services.AddChatCraftApplication(builder.Configuration);
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<OperatorSessionRegistry>();
builder.Services.AddScoped<IOperatorSession, HttpOperatorSession>();
builder.Services.AddScoped<CompanySession>();
builder.Services.AddScoped<IPanelOwner>(sp => sp.GetRequiredService<CompanySession>());
builder.Services.AddScoped<IMembershipRepository, MembershipRepository>();
builder.Services.AddScoped<MembershipService>();
builder.Services.AddScoped<IPasswordHasher<PanelUser>, PasswordHasher<PanelUser>>();
builder.Services.Configure<PasswordHasherOptions>(options => options.IterationCount = 210000);
builder.Services.AddPanelApplication();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.Cookie.Name = "chatcraft.session";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.SlidingExpiration = false;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.LoginPath = "/auth/login";
    options.Events.OnRedirectToAccessDenied = context =>
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToLogin = context =>
    {
        if (context.Request.Path.StartsWithSegments("/api")) context.Response.StatusCode = 401;
        else context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    };
    options.Events.OnValidatePrincipal = CompanySession.ValidateAsync;
});
builder.Services.AddAuthorization();
builder.Services.AddAntiforgery(options => options.Cookie.Name = "chatcraft.antiforgery");
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("operator-login", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress ?? IPAddress.None,
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true }));
});
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    var trustedAddress = builder.Configuration["Proxy:TrustedAddress"];
    if (!string.IsNullOrWhiteSpace(trustedAddress)) options.KnownProxies.Add(IPAddress.Parse(trustedAddress));
});

var app = builder.Build();
app.UseForwardedHeaders();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.UseRateLimiter();

if (args.Contains("--migrate", StringComparer.Ordinal))
{
    await app.Services.MigrateChatCraftAsync();
    return;
}

app.MapChatCraftApi();
app.MapPanelApi();
app.MapMembership();
app.MapGet("/api/session", (ClaimsPrincipal user) => Results.Ok(new { name = user.Identity!.Name }))
    .RequireAuthorization();
app.MapPost("/api/session/logout", async (HttpContext context, OperatorSessionRegistry sessions) =>
{
    if (context.Request.Headers["X-ChatCraft"] != "1") return Results.BadRequest();
    sessions.Revoke(context.User.FindFirstValue("sid")!);
    await context.SignOutAsync();
    return Results.NoContent();
}).RequireAuthorization();

app.Run();

namespace ChatCraft.Application
{
    public sealed class ApiProgram { }
}
