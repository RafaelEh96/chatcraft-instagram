using System.Net;
using System.Net.Http.Json;
using ChatCraft.Contracts.Panel;
using ChatCraft.Web;
using System.Text.RegularExpressions;
using ChatCraft.Domain.Enums;
using ChatCraft.Infrastructure.Context;
using ChatCraft.Infrastructure.Meta;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ChatCraft.Domain.Tests;

[Collection(PostgresQueueGroup.Name)]
public sealed class InstagramConnectionTests
{
    [PostgresFlowFact]
    public async Task AuthenticatedPanelConnectsOnceAndKeepsPreviousCredentialOnFailedSubscription()
    {
        var graph = new GraphStub();
        await using var factory = new WebApplicationFactory<ChatCraft.Application.ApiProgram>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:ChatCraft", Environment.GetEnvironmentVariable("CHATCRAFT_FLOW_TEST_DB")!);
            builder.UseSetting("Operator:Username", "operator");
            builder.UseSetting("Operator:Password", "local-test-password");
            builder.UseSetting("Meta:GraphApiVersion", "v24.0");
            builder.UseSetting("Meta:AppId", "test");
            builder.UseSetting("Meta:AppSecret", "test-secret");
            builder.UseSetting("Meta:ConfigId", "test-config");
            builder.UseSetting("Meta:RedirectUri", "https://localhost/integracoes/instagram/oauth/callback");
            builder.ConfigureServices(services => services.AddHttpClient("chatcraft-graph")
                .ConfigurePrimaryHttpMessageHandler(() => graph));
            builder.ConfigureServices(services => services.AddSingleton<IMetaInstagramClient>(provider =>
                new MetaInstagramClient(new HttpClient(graph) { BaseAddress = new Uri("https://graph.test/") },
                    provider.GetRequiredService<MetaApiOptions>())));
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
            { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatCraftContext>();
        await db.Database.MigrateAsync();

        const string start = "/integracoes/instagram/oauth/iniciar";
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync(start)).StatusCode);
        var login = await client.GetStringAsync("/auth/login");
        var token = Regex.Match(login, "name=__RequestVerificationToken value=\\\"([^\\\"]+)").Groups[1].Value;
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["username"] = "operator", ["password"] = "local-test-password", ["__RequestVerificationToken"] = token
        });
        using var signedIn = await client.PostAsync("/auth/login", form);
        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
        var session = signedIn.Headers.GetValues("Set-Cookie")
            .Single(value => value.StartsWith("chatcraft.session=", StringComparison.Ordinal)).Split(';')[0];
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/painel")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/metrics")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready")).StatusCode);

        async Task<string> StartAsync()
        {
            var location = (await client.GetAsync(start)).Headers.Location!;
            Assert.Equal("www.facebook.com", location.Host);
            var state = QueryHelpers.ParseQuery(location.Query)["state"].ToString();
            return $"/integracoes/instagram/oauth/callback?state={state}&code=test-code";
        }

        try
        {
            var callback = await StartAsync();
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(callback)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(callback)).StatusCode);
            var connected = await db.InstagramAccounts.AsNoTracking().SingleAsync(x => x.MetaAccountId == graph.Account);
            Assert.Equal(EConnectionStatus.Operational, connected.Status);
            Assert.NotNull(connected.ActiveCredentialId);

            graph.RefuseSubscription = true;
            Assert.Equal(HttpStatusCode.BadGateway, (await client.GetAsync(await StartAsync())).StatusCode);
            var account = await db.InstagramAccounts.AsNoTracking().Include(x => x.Credentials)
                .SingleAsync(x => x.Id == connected.Id);
            Assert.Equal(connected.ActiveCredentialId, account.ActiveCredentialId);
            Assert.Single(account.Credentials, x => x.Status == ECredentialStatus.Active);
            Assert.Single(account.Credentials, x => x.Status == ECredentialStatus.Inactive);
            await VerifyWebAsync(factory, client, session, connected.Id);
        }
        finally
        {
            await db.InstagramAccounts.Where(x => x.MetaAccountId == graph.Account).ExecuteDeleteAsync();
        }
    }

    private static async Task VerifyWebAsync(WebApplicationFactory<ChatCraft.Application.ApiProgram> api,
        HttpClient client, string session, Guid accountId)
    {
        await using var web = new WebApplicationFactory<WebProgram>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Api:BaseUrl", "https://localhost/");
            builder.ConfigureServices(services => services.AddHttpClient("api")
                .ConfigurePrimaryHttpMessageHandler(() => api.Server.CreateHandler()));
        });
        using var browser = web.CreateClient(new WebApplicationFactoryClientOptions
            { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync("/painel")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/api/panel/rules")).StatusCode);
        using var anonymous = api.CreateClient(new WebApplicationFactoryClientOptions
            { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/panel/accounts")).StatusCode);
        var model = new AutomationEditModel { AccountId = accountId, Name = "HTTP automation" };
        const string path = "/api/panel/rules";
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(path, model)).StatusCode);
        client.DefaultRequestHeaders.Add("X-ChatCraft", "1");
        using var saved = await client.PostAsJsonAsync(path, model);
        saved.EnsureSuccessStatusCode();
        var id = await saved.Content.ReadFromJsonAsync<Guid>();
        using var paused = await client.PostAsJsonAsync(path + "/pause", new PauseRuleRequest(accountId, id, true));
        Assert.Equal(HttpStatusCode.NoContent, paused.StatusCode);
        var rules = await client.GetFromJsonAsync<PanelRule[]>(path);
        Assert.False(Assert.Single(rules!, x => x.Id == id).IsEnabled);

        browser.DefaultRequestHeaders.Add("Cookie", session);
        var html = await browser.GetStringAsync("/painel");
        Assert.Contains("HTTP automation", html);
        Assert.DoesNotContain(session.Split('=')[1], html);
        var csrf = Regex.Match(html, "name=\\\"__RequestVerificationToken\\\"[^>]*value=\\\"([^\\\"]+)").Groups[1].Value;
        Assert.NotEmpty(csrf);
        using var logout = new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = csrf });
        Assert.Equal(HttpStatusCode.Redirect, (await browser.PostAsync("/auth/logout", logout)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(path)).StatusCode);
    }

    private sealed class GraphStub : HttpMessageHandler
    {
        public string Account { get; } = $"oauth-{Guid.NewGuid():N}";
        public bool RefuseSubscription { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.RequestUri!.AbsolutePath switch
            {
                "/oauth/access_token" => """{"access_token":"fake-token"}""",
                "/me" => """{"client_business_id":"business"}""",
                var path when path.EndsWith("/media", StringComparison.Ordinal) => """{"data":[]}""",
                "/me/assigned_instagram_accounts" => $$"""{"data":[{"id":"{{Account}}","username":"test"}]}""",
                var path when path == $"/{Account}/subscribed_apps" =>
                    RefuseSubscription ? """{"success":false}""" : """{"success":true}""",
                _ => throw new InvalidOperationException("Unexpected Graph request")
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }
}
