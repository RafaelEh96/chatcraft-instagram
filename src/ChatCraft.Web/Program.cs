using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Encodings.Web;
using System.Net;
using ChatCraft.Infrastructure.Context;
using ChatCraft.Infrastructure.Meta;
using ChatCraft.Infrastructure.Queue;
using ChatCraft.Domain.Enums;
using ChatCraft.Domain.Models.Automation;
using ChatCraft.Domain.Models.Delivery;
using ChatCraft.Domain.Models.Event;
using ChatCraft.Domain.Models.Job;
using ChatCraft.Web.Workers;
using ChatCraft.Web;
using ChatCraft.Web.Panel;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);
var connectionString = builder.Configuration.GetConnectionString("ChatCraft")
    ?? Environment.GetEnvironmentVariable("CHATCRAFT_DB")
    ?? "Host=localhost;Port=5432;Database=chatcraft;Username=chatcraft;Password=chatcraft_local_only";

builder.Services.AddChatCraftContext(connectionString);
var metaOptions = new MetaApiOptions();
builder.Configuration.GetSection(MetaApiOptions.SectionName).Bind(metaOptions);
builder.Services.AddSingleton(metaOptions);
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("ChatCraft");
var keyPath = builder.Configuration["DataProtection:KeyPath"];
if (!string.IsNullOrWhiteSpace(keyPath))
{
    Directory.CreateDirectory(keyPath);
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keyPath));
}
builder.Services.AddSingleton<ICredentialProtector, DataProtectionCredentialProtector>();
builder.Services.AddSingleton<TrackingTokenService>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<PostgresJobStore>();
builder.Services.Configure<WorkerOptions>(builder.Configuration.GetSection("Worker"));
builder.Services.Configure<TrackingOptions>(builder.Configuration.GetSection("Tracking"));
var workerOptions = builder.Configuration.GetSection("Worker").Get<WorkerOptions>() ?? new WorkerOptions();
if (workerOptions.Enabled) builder.Services.AddHostedService<DeliveryQueueWorker>();
builder.Services.AddHttpClient<IMetaInstagramClient, MetaInstagramClient>((_, client) =>
{
    if (!string.IsNullOrWhiteSpace(metaOptions.GraphApiVersion)) client.BaseAddress = metaOptions.GraphBaseUri;
});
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
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<ChatCraftContext>().Database.MigrateAsync();
    return;
}

app.MapGet("/health/live", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
app.MapGet("/health/ready", async (ChatCraftContext db, CancellationToken ct) =>
{
    try { return await db.Database.CanConnectAsync(ct) ? Results.Ok(new { status = "ready" }) : Results.StatusCode(StatusCodes.Status503ServiceUnavailable); }
    catch { return Results.StatusCode(StatusCodes.Status503ServiceUnavailable); }
}).AllowAnonymous();

app.MapGet("/webhooks/meta/instagram", (HttpRequest request, MetaApiOptions options) =>
{
    var mode = request.Query["hub.mode"].ToString();
    var verifyToken = request.Query["hub.verify_token"].ToString();
    var challenge = request.Query["hub.challenge"].ToString();
    var expected = Encoding.UTF8.GetBytes(options.WebhookVerifyToken);
    var supplied = Encoding.UTF8.GetBytes(verifyToken);
    return mode == "subscribe" && expected.Length > 0 && supplied.Length == expected.Length
        && CryptographicOperations.FixedTimeEquals(expected, supplied)
        ? Results.Text(challenge) : Results.Unauthorized();
}).AllowAnonymous();

app.MapPost("/webhooks/meta/instagram", async (HttpContext context, ChatCraftContext db, MetaApiOptions options, CancellationToken ct) =>
{
    if (context.Request.ContentLength > 1_048_576) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
    using var body = new MemoryStream();
    await context.Request.Body.CopyToAsync(body, ct);
    var rawBody = body.ToArray();
    if (!WebhookSignatureVerifier.Verify(rawBody, context.Request.Headers["X-Hub-Signature-256"], options.AppSecret)) return Results.Unauthorized();
    IReadOnlyList<MetaInbound> events;
    try { events = MetaWebhookParser.Parse(rawBody); }
    catch (JsonException) { return Results.BadRequest(); }
    var now = DateTimeOffset.UtcNow;

    foreach (var inbound in events)
    {
        if (inbound is MetaComment ownComment && ownComment.AuthorIgsid == ownComment.MetaAccountId) continue;
        var account = await db.InstagramAccounts.SingleOrDefaultAsync(x => x.MetaAccountId == inbound.MetaAccountId && x.Status == EConnectionStatus.Operational, ct);
        if (account is null) continue;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            if (await db.InboundEvents.AnyAsync(x => x.AccountId == account.Id && x.EventKey == inbound.EventKey, ct))
            { await transaction.CommitAsync(ct); continue; }
            InboundEvent stored;
            if (inbound is MetaComment comment)
            {
                var payload = JsonSerializer.Serialize(new { comment.CommentId, comment.MediaId, comment.AuthorIgsid, comment.Text });
                var commentEvent = new CommentReceived(account.Id, comment.EventKey, now, comment.NotificationAtUtc, payload,
                    comment.CommentId, comment.MediaId, comment.AuthorIgsid, comment.Text);
                stored = commentEvent;
                db.InboundEvents.Add(stored);
                var rules = await db.AutomationRules.Include(x => x.Revisions).Where(x => x.AccountId == account.Id).ToListAsync(ct);
                var selected = AutomationRuleSelector.Select(rules, account.Id, comment.MediaId, comment.Text);
                if (selected is not null)
                {
                    var delivery = new Delivery(account.Id, selected.Id, selected.CurrentRevision, comment.CommentId,
                        comment.MediaId, DateTimeOffset.MinValue, comment.AuthorIgsid);
                    db.Deliveries.Add(delivery);
                    db.QueueJobs.Add(new QueueJob(account.Id, "first:" + delivery.Id.ToString("N"), EJobType.Comment,
                        EJobStatus.Queued, now, DateTimeOffset.MinValue, 0, 0, commentEvent.Id));
                }
            }
            else if (inbound is MetaInteraction interaction)
            {
                var payload = JsonSerializer.Serialize(new { interaction.SenderIgsid, interaction.MessageId, interaction.ReplyPayload, interaction.Text });
                var interactionEvent = new InteractionReceived(account.Id, interaction.EventKey, now, interaction.OccurredAtUtc, payload,
                    interaction.SenderIgsid, interaction.ReplyPayload ?? "", interaction.MessageId, interaction.Text ?? "");
                stored = interactionEvent;
                db.InboundEvents.Add(stored);
                db.QueueJobs.Add(new QueueJob(account.Id, "interaction:" + interactionEvent.Id.ToString("N"), EJobType.Interaction,
                    EJobStatus.Queued, now, DateTimeOffset.MinValue, 0, 0, interactionEvent.Id));
            }
            else { await transaction.CommitAsync(ct); continue; }
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            if (await db.InboundEvents.AnyAsync(x => x.AccountId == account.Id && x.EventKey == inbound.EventKey, ct)) continue;
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    }
    return Results.Ok();
}).AllowAnonymous();

app.MapGet("/metrics", async (ChatCraftContext db, CancellationToken ct) =>
{
    var queued = await db.QueueJobs.CountAsync(x => x.Status == EJobStatus.Queued, ct);
    var uncertain = await db.QueueJobs.CountAsync(x => x.Status == EJobStatus.Uncertain, ct);
    var operationalAccounts = await db.InstagramAccounts.CountAsync(x => x.Status == EConnectionStatus.Operational, ct);
    return Results.Ok(new { queued_jobs = queued, uncertain_jobs = uncertain, operational_accounts = operationalAccounts });
}).RequireAuthorization();

app.MapGet("/r/{token}", async (string token, HttpContext context, ChatCraftContext db, CancellationToken ct) =>
{
    if (HttpMethods.IsHead(context.Request.Method)) return Results.StatusCode(StatusCodes.Status405MethodNotAllowed);
    var tokenHash = TrackingTokenService.Hash(token);
    var link = await db.TrackedLinks.SingleOrDefaultAsync(x => x.TokenHash == tokenHash && x.ExpiresAtUtc > DateTimeOffset.UtcNow, ct);
    if (link is null || !Uri.TryCreate(link.DestinationUrl, UriKind.Absolute, out var destination) || destination.Scheme != Uri.UriSchemeHttps) return Results.NotFound();
    var userAgent = context.Request.Headers.UserAgent.ToString();
    var preview = userAgent.Contains("facebookexternalhit", StringComparison.OrdinalIgnoreCase)
        || userAgent.Contains("Facebot", StringComparison.OrdinalIgnoreCase)
        || userAgent.Contains("meta-externalagent", StringComparison.OrdinalIgnoreCase)
        || userAgent.Contains("preview", StringComparison.OrdinalIgnoreCase);
    await using var transaction = await db.Database.BeginTransactionAsync(ct);
    var deliveries = await db.Deliveries.FromSqlInterpolated($"SELECT * FROM deliveries WHERE id = {link.DeliveryId} FOR UPDATE").ToListAsync(ct);
    var delivery = deliveries.SingleOrDefault();
    if (delivery is null) return Results.NotFound();
    if (!preview)
    {
        delivery.RecordOpen(DateTimeOffset.UtcNow);
        db.LinkOpens.Add(new ChatCraft.Domain.Models.Tracking.LinkOpen(link.Id, DateTimeOffset.UtcNow));
        await db.SaveChangesAsync(ct);
    }
    await transaction.CommitAsync(ct);
    return Results.Redirect(destination.ToString());
}).AllowAnonymous();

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

app.MapGet("/integracoes/instagram/oauth/iniciar", async (HttpContext context, ChatCraftContext db, MetaApiOptions options) =>
{
    var sessionId = context.User.FindFirstValue("sid");
    if (string.IsNullOrWhiteSpace(sessionId)) return Results.Unauthorized();
    var state = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
    var stateHash = SHA256.HashData(Encoding.UTF8.GetBytes(state));
    var sessionHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sessionId)));
    db.OAuthStates.Add(new ChatCraft.Domain.Models.Account.OAuthState(stateHash, sessionHash, DateTimeOffset.UtcNow.AddMinutes(10)));
    await db.SaveChangesAsync();
    try { return Results.Redirect(options.CreateOAuthUri(state).ToString()); }
    catch (InvalidOperationException) { return Results.Problem("A configuração Unified do Instagram está incompleta.", statusCode: StatusCodes.Status503ServiceUnavailable); }
}).RequireAuthorization();

app.MapGet("/integracoes/instagram/oauth/callback", async (HttpContext context, ChatCraftContext db,
    IMetaInstagramClient meta, ICredentialProtector protector, CancellationToken ct) =>
{
    var state = context.Request.Query["state"].ToString();
    var sessionId = context.User.FindFirstValue("sid");
    if (string.IsNullOrWhiteSpace(state) || string.IsNullOrWhiteSpace(sessionId)) return Results.BadRequest("Retorno OAuth inválido.");
    var stateHash = SHA256.HashData(Encoding.UTF8.GetBytes(state));
    var storedState = await db.OAuthStates.SingleOrDefaultAsync(x => x.StateHash == stateHash, ct);
    var sessionHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sessionId)));
    if (storedState is null || !storedState.TryConsume(sessionHash, DateTimeOffset.UtcNow)) return Results.BadRequest("State OAuth inválido, vencido ou já usado.");
    try { await db.SaveChangesAsync(ct); }
    catch (DbUpdateConcurrencyException) { return Results.BadRequest("State OAuth já consumido."); }
    if (!string.IsNullOrEmpty(context.Request.Query["error"])) return Results.Content("A autorização foi cancelada. Volte ao painel e tente novamente.");
    var code = context.Request.Query["code"].ToString();
    if (string.IsNullOrWhiteSpace(code)) return Results.BadRequest("A Meta não retornou o código de autorização.");

    try
    {
        var access = await meta.ExchangeCodeAsync(code, ct);
        var businessId = await meta.GetClientBusinessIdAsync(access.Token, ct);
        var assets = await meta.GetAssignedInstagramAccountsAsync(access.Token, ct);
        if (assets.Count == 0) return Results.Content("Nenhum perfil profissional foi compartilhado com esta configuração Meta.");
        if (assets.Count != 1) return Results.Content("Para evitar uma inscrição arbitrária, compartilhe exatamente um perfil profissional nesta conexão MVP.", "text/plain", statusCode: StatusCodes.Status409Conflict);

        var pending = new List<(ChatCraft.Domain.Models.Account.InstagramAccount Account, ChatCraft.Domain.Models.Account.InstagramCredential Credential)>();
        foreach (var asset in assets)
        {
            var account = await db.InstagramAccounts.Include(x => x.Credentials).SingleOrDefaultAsync(x => x.MetaAccountId == asset.Id, ct);
            if (account is null)
            {
                account = new ChatCraft.Domain.Models.Account.InstagramAccount(asset.Id, businessId,
                    ChatCraft.Domain.Enums.EConnectionStatus.Pending, 1, null, []);
                db.InstagramAccounts.Add(account);
            }
            var credential = new ChatCraft.Domain.Models.Account.InstagramCredential(account.Id,
                protector.Protect(access.Token), ChatCraft.Domain.Enums.ETokenKind.System, access.ExpiresAtUtc,
                ChatCraft.Domain.Enums.ECredentialStatus.Inactive);
            account.AddCredential(credential);
            db.InstagramCredentials.Add(credential);
            pending.Add((account, credential));
        }
        await db.SaveChangesAsync(ct);

        var activated = 0;
        foreach (var candidate in pending)
        {
            await meta.SubscribeAccountAsync(candidate.Account.MetaAccountId, access.Token, ct);
            candidate.Account.MarkOperational(candidate.Credential.Id);
            await db.SaveChangesAsync(ct);
            activated++;
        }
        return Results.Content($"Conexão confirmada para {activated} perfil(is), com inscrição do webhook aprovada.");
    }
    catch (MetaApiException error)
    {
        return Results.Problem($"A Meta recusou uma etapa da conexão (HTTP {error.StatusCode}). A credencial anterior, se houver, continua ativa.", statusCode: StatusCodes.Status502BadGateway);
    }
    catch (DbUpdateConcurrencyException)
    {
        return Results.Problem("Outra conexão foi concluída para esta conta. Recarregue o painel e tente novamente.", statusCode: StatusCodes.Status409Conflict);
    }
    catch (InvalidOperationException)
    {
        return Results.Problem("Não foi possível concluir a conexão. Confira a configuração e tente novamente.", statusCode: StatusCodes.Status502BadGateway);
    }
}).RequireAuthorization();

app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();

public partial class Program { }
