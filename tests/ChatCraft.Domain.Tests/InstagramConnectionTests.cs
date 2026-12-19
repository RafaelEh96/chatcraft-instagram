using System.Net;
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
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:ChatCraft", Environment.GetEnvironmentVariable("CHATCRAFT_FLOW_TEST_DB")!);
            builder.UseSetting("Worker:Enabled", "false");
            builder.UseSetting("Operator:Username", "operator");
            builder.UseSetting("Operator:Password", "local-test-password");
            builder.UseSetting("Meta:GraphApiVersion", "v24.0");
            builder.UseSetting("Meta:AppId", "test");
            builder.UseSetting("Meta:AppSecret", "test-secret");
            builder.UseSetting("Meta:ConfigId", "test-config");
            builder.UseSetting("Meta:RedirectUri", "https://localhost/integracoes/instagram/oauth/callback");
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
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostAsync("/auth/login", form)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/painel")).StatusCode);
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
        }
        finally
        {
            await db.InstagramAccounts.Where(x => x.MetaAccountId == graph.Account).ExecuteDeleteAsync();
        }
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
                "/me/assigned_instagram_accounts" => $$"""{"data":[{"id":"{{Account}}","username":"test"}]}""",
                var path when path == $"/{Account}/subscribed_apps" =>
                    RefuseSubscription ? """{"success":false}""" : """{"success":true}""",
                _ => throw new InvalidOperationException("Unexpected Graph request")
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }
}
