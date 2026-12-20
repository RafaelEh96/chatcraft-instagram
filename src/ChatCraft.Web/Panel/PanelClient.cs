using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ChatCraft.Contracts.Panel;
using Microsoft.AspNetCore.Components.Authorization;

namespace ChatCraft.Web.Panel;

public sealed class PanelClient : IDisposable
{
    private readonly IHttpClientFactory clients;
    private readonly AuthenticationStateProvider authentication;
    private volatile Task<AuthenticationState>? changedState;

    public PanelClient(IHttpClientFactory clients, AuthenticationStateProvider authentication)
    {
        this.clients = clients;
        this.authentication = authentication;
        authentication.AuthenticationStateChanged += OnAuthenticationStateChanged;
    }

    private void OnAuthenticationStateChanged(Task<AuthenticationState> state) => changedState = state;

    public void Dispose() => authentication.AuthenticationStateChanged -= OnAuthenticationStateChanged;

    public Task<PanelFeatures> GetFeaturesAsync(CancellationToken ct = default) =>
        GetAsync<PanelFeatures>("features", ct);

    public Task<CompanyList> GetCompaniesAsync(CancellationToken ct = default) =>
        GetAsync<CompanyList>("companies", ct);

    public async Task<IdRequest> JoinCompanyAsync(CompanyRequest request, CancellationToken ct = default)
    {
        using var response = await SendAsync("companies/join", JsonContent.Create(request), ct);
        return await ReadAsync<IdRequest>(response, ct);
    }

    public async Task<InviteResponse> CreateInviteAsync(CancellationToken ct = default)
    {
        using var response = await SendAsync("companies/invite", JsonContent.Create(new { }), ct);
        return await ReadAsync<InviteResponse>(response, ct);
    }

    public async Task RemoveMemberAsync(Guid memberId, CancellationToken ct = default)
    {
        using var response = await SendAsync("companies/remove", JsonContent.Create(new IdRequest(memberId)), ct);
    }

    public Task<IReadOnlyList<PanelAccount>> GetAccountsAsync(CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<PanelAccount>>("accounts", ct);

    public Task<IReadOnlyList<PanelRule>> GetRulesAsync(CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<PanelRule>>("rules", ct);

    public Task<MediaCatalogResult> GetMediaAsync(Guid accountId, CancellationToken ct = default) =>
        GetAsync<MediaCatalogResult>($"media/{accountId:D}", ct);

    public async Task<Guid> SaveAsync(AutomationEditModel model, CancellationToken ct = default)
    {
        using var response = await SendAsync("rules", JsonContent.Create(model), ct);
        return await ReadAsync<Guid>(response, ct);
    }

    public async Task SetPausedAsync(Guid accountId, Guid ruleId, bool paused, CancellationToken ct = default)
    {
        var body = JsonContent.Create(new PauseRuleRequest(accountId, ruleId, paused));
        using var response = await SendAsync("rules/pause", body, ct);
    }

    private async Task<T> GetAsync<T>(string route, CancellationToken ct)
    {
        using var response = await SendAsync(route, null, ct);
        return await ReadAsync<T>(response, ct);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(ct)
                ?? throw new InvalidOperationException("A API retornou uma resposta vazia.");
        }
        catch (JsonException error)
        {
            throw new InvalidOperationException("A API retornou uma resposta inválida.", error);
        }
    }

    private async Task<HttpResponseMessage> SendAsync(string route, JsonContent? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, $"/api/panel/{route}")
        {
            Content = body
        };
        var user = (await (changedState ?? authentication.GetAuthenticationStateAsync())).User;
        var cookie = user.FindFirst("api_cookie")?.Value;
        if (user.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(cookie))
            throw new UnauthorizedAccessException();

        request.Headers.Add("Cookie", $"chatcraft.session={cookie}");
        if (body is not null) request.Headers.Add("X-ChatCraft", "1");
        using var client = clients.CreateClient("api");
        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException("Não foi possível acessar a API do painel.", ex);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new InvalidOperationException("A API do painel demorou para responder.", ex);
        }

        if (response.IsSuccessStatusCode) return response;
        using (response)
        {
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.Redirect)
                throw new UnauthorizedAccessException();
            if (response.StatusCode == HttpStatusCode.BadRequest && response.Content.Headers.ContentType?.MediaType == "application/json")
            {
                var error = await ReadAsync<PanelError>(response, ct);
                throw new InvalidOperationException(error.Message);
            }
            throw new InvalidOperationException("Não foi possível concluir a operação no painel. Tente novamente.");
        }
    }
}
