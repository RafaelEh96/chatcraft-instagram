using System.Net;
using System.Security.Claims;
using ChatCraft.Web;
using ChatCraft.Web.Panel;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);
var api = new Uri(builder.Configuration["Api:BaseUrl"] ?? "https://localhost:7117/");
builder.Services.AddHttpClient("api", client => client.BaseAddress = api)
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false });
builder.Services.AddScoped<PanelClient>();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddAuthentication("ApiSession")
    .AddScheme<AuthenticationSchemeOptions, ApiAuthenticationHandler>("ApiSession", _ => { });
builder.Services.AddAuthorization();
builder.Services.AddAntiforgery(options => options.Cookie.Name = "chatcraft.front.csrf");
var protection = builder.Services.AddDataProtection().SetApplicationName("ChatCraft.Web");
if (builder.Configuration["DataProtection:KeyPath"] is { Length: > 0 } path)
    protection.PersistKeysToFileSystem(new DirectoryInfo(path));
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    if (builder.Configuration["Proxy:TrustedAddress"] is { Length: > 0 } address)
        options.KnownProxies.Add(IPAddress.Parse(address));
});

var app = builder.Build();
app.UseForwardedHeaders();
app.MapStaticAssets();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.MapGet("/health/live", () => Results.Ok());
if (app.Environment.IsDevelopment())
{
    // In production Caddy routes these browser navigations directly to the API.
    app.MapGet("/auth/cadastro", () => Results.Redirect(new Uri(api, "auth/cadastro").AbsoluteUri));
    app.MapGet("/auth/login", () => Results.Redirect(new Uri(api, "auth/login").AbsoluteUri));
    app.MapGet("/integracoes/instagram/oauth/iniciar", () =>
        Results.Redirect(new Uri(api, "integracoes/instagram/oauth/iniciar").AbsoluteUri));
}

app.MapPost("/empresas/selecionar", async (HttpContext context, IAntiforgery antiforgery, IHttpClientFactory clients) =>
{
    try { await antiforgery.ValidateRequestAsync(context); }
    catch (AntiforgeryValidationException) { return Results.BadRequest("Atualize a página e tente novamente."); }
    var form = await context.Request.ReadFormAsync(context.RequestAborted);
    if (!Guid.TryParse(form["id"], out var id)) return Results.BadRequest();
    using var client = clients.CreateClient("api");
    using var request = new HttpRequestMessage(HttpMethod.Post, "api/panel/companies/select")
    {
        Content = JsonContent.Create(new ChatCraft.Contracts.Panel.IdRequest(id))
    };
    request.Headers.Add("X-ChatCraft", "1");
    request.Headers.Add("Cookie", $"chatcraft.session={context.User.FindFirstValue("api_cookie")}");
    using var response = await client.SendAsync(request, context.RequestAborted);
    if (!response.IsSuccessStatusCode) return Results.Redirect("/empresas");
    var cookie = response.Headers.GetValues("Set-Cookie").Single(x => x.StartsWith("chatcraft.session=", StringComparison.Ordinal));
    context.Response.Headers.Append("Set-Cookie", cookie);
    return Results.Redirect("/painel");
}).RequireAuthorization();

app.MapPost("/auth/logout", async (HttpContext context, IAntiforgery antiforgery, IHttpClientFactory clients) =>
{
    try { await antiforgery.ValidateRequestAsync(context); }
    catch (AntiforgeryValidationException) { return Results.BadRequest("Token antifalsificação inválido."); }
    using var request = new HttpRequestMessage(HttpMethod.Post, "api/session/logout");
    request.Headers.Add("X-ChatCraft", "1");
    request.Headers.Add("Cookie", $"chatcraft.session={context.User.FindFirstValue("api_cookie")}");
    try
    {
        using var client = clients.CreateClient("api");
        using var response = await client.SendAsync(request, context.RequestAborted);
        if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.Unauthorized)
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
    catch (Exception ex) when (ex is HttpRequestException ||
        ex is OperationCanceledException && !context.RequestAborted.IsCancellationRequested)
    {
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
    context.Response.Cookies.Delete("chatcraft.session", new CookieOptions { Path = "/", Secure = true, HttpOnly = true });
    return Results.Redirect("/");
}).RequireAuthorization();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();

namespace ChatCraft.Web
{
    public sealed class WebProgram { }
}
