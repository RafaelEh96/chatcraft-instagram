using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace ChatCraft.Web.Panel;

internal sealed class ApiAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger, UrlEncoder encoder, IHttpClientFactory clients)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    private bool unavailable;

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (Request.Path == "/health/live" || !Request.Cookies.TryGetValue("chatcraft.session", out var cookie)
            || string.IsNullOrEmpty(cookie) || cookie.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_'))
            return AuthenticateResult.NoResult();

        try { return await ValidateAsync(cookie); }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
            || ex is OperationCanceledException && !Context.RequestAborted.IsCancellationRequested)
        {
            unavailable = true;
            return AuthenticateResult.Fail("Não foi possível verificar a sessão.");
        }
    }

    private async Task<AuthenticateResult> ValidateAsync(string cookie)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Context.RequestAborted);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        using var client = clients.CreateClient("api");
        using var request = new HttpRequestMessage(HttpMethod.Get, "api/session");
        request.Headers.Add("Cookie", $"chatcraft.session={cookie}");
        using var response = await client.SendAsync(request, timeout.Token);
        if (response.StatusCode == HttpStatusCode.Unauthorized) return AuthenticateResult.NoResult();
        response.EnsureSuccessStatusCode();
        var session = await response.Content.ReadFromJsonAsync<SessionInfo>(timeout.Token);
        if (string.IsNullOrEmpty(session?.Name)) return AuthenticateResult.Fail("Sessão inválida.");

        // Only the server-side Blazor circuit carries this identity. Never serialize it into component state.
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, session.Name), new Claim("api_cookie", cookie)], Scheme.Name));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        if (unavailable) Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        else Response.Redirect("/auth/login");
        return Task.CompletedTask;
    }

    private sealed record SessionInfo(string Name);
}
