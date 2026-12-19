using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Net;
using ChatCraft.Application;
using ChatCraft.Application.Endpoints;
using ChatCraft.Web.Workers;
using ChatCraft.Web;
using ChatCraft.Web.Panel;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);
builder.Services.AddChatCraftApplication(builder.Configuration);
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("ChatCraft");
var keyPath = builder.Configuration["DataProtection:KeyPath"];
if (!string.IsNullOrWhiteSpace(keyPath))
{
    Directory.CreateDirectory(keyPath);
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keyPath));
}
var workerOptions = builder.Configuration.GetSection("Worker").Get<WorkerOptions>() ?? new WorkerOptions();
if (workerOptions.Enabled) builder.Services.AddHostedService<DeliveryQueueWorker>();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddChatCraftPanel();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.Cookie.Name = "chatcraft.session";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.SlidingExpiration = false;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.LoginPath = "/auth/login";
    options.Events.OnValidatePrincipal = context =>
    {
        var sid = context.Principal?.FindFirstValue("sid");
        var sessions = context.HttpContext.RequestServices.GetRequiredService<OperatorSessionRegistry>();
        if (!string.IsNullOrWhiteSpace(sid) && sessions.IsActive(sid)) return Task.CompletedTask;
        context.RejectPrincipal();
        return context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    };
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
app.UseHttpsRedirection();
app.UseStaticFiles();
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
app.MapGet("/auth/login", (HttpContext context, IAntiforgery antiforgery) =>
{
    var tokens = antiforgery.GetAndStoreTokens(context);
    var token = HtmlEncoder.Default.Encode(tokens.RequestToken ?? string.Empty);
    return Results.Content($"<!doctype html><html lang=pt-br><meta charset=utf-8><title>Entrar · ChatCraft</title><h1>Entrar no ChatCraft</h1><form method=post><input type=hidden name=__RequestVerificationToken value=\"{token}\"><label>Usuário <input name=username autocomplete=username required></label><label>Senha <input type=password name=password autocomplete=current-password required></label><button>Entrar</button></form>", "text/html; charset=utf-8");
}).AllowAnonymous();

app.MapPost("/auth/login", async (HttpContext context, IConfiguration config, IAntiforgery antiforgery, OperatorSessionRegistry sessions) =>
{
    try { await antiforgery.ValidateRequestAsync(context); }
    catch (AntiforgeryValidationException) { return Results.BadRequest("Token antifalsificação inválido."); }
    var form = await context.Request.ReadFormAsync();
    var expectedUser = config["Operator:Username"];
    var expectedPassword = config["Operator:Password"];
    var suppliedPassword = Encoding.UTF8.GetBytes(form["password"].ToString());
    var expectedBytes = Encoding.UTF8.GetBytes(expectedPassword ?? string.Empty);
    if (string.IsNullOrEmpty(expectedUser) || expectedBytes.Length == 0
        || !string.Equals(form["username"].ToString(), expectedUser, StringComparison.Ordinal)
        || suppliedPassword.Length != expectedBytes.Length
        || !CryptographicOperations.FixedTimeEquals(suppliedPassword, expectedBytes))
        return Results.Content("Credenciais inválidas ou Operator não configurado.", "text/plain", statusCode: StatusCodes.Status401Unauthorized);

    var sid = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
    sessions.Register(sid, DateTimeOffset.UtcNow.AddHours(8));
    await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
        new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, expectedUser), new Claim("sid", sid)], CookieAuthenticationDefaults.AuthenticationScheme)));
    return Results.Redirect("/painel");
}).AllowAnonymous().RequireRateLimiting("operator-login");

app.MapPost("/auth/logout", async (HttpContext context, IAntiforgery antiforgery, OperatorSessionRegistry sessions) =>
{
    try { await antiforgery.ValidateRequestAsync(context); }
    catch (AntiforgeryValidationException) { return Results.BadRequest("Token antifalsificação inválido."); }
    var sid = context.User.FindFirstValue("sid");
    if (!string.IsNullOrWhiteSpace(sid)) sessions.Revoke(sid);
    await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Redirect("/");
}).RequireAuthorization();

app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();

public partial class Program { }
