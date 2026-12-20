using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using ChatCraft.Application;
using ChatCraft.Contracts.Panel;
using ChatCraft.Domain.Enums;
using ChatCraft.Domain.Models.Account;
using ChatCraft.Infrastructure.Context;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ChatCraft.Domain.Tests;

[Collection(PostgresQueueGroup.Name)]
public sealed class CompanyIsolationTests
{
    private const string Companies = "/api/panel/companies";
    private const string Rules = "/api/panel/rules";

    [PostgresFlowFact]
    public async Task TenantIsBoundToMembershipAndSwitchRevokesThePreviousSession()
    {
        await using var api = new WebApplicationFactory<ApiProgram>().WithWebHostBuilder(builder =>
            builder.UseSetting("ConnectionStrings:ChatCraft", Environment.GetEnvironmentVariable("CHATCRAFT_FLOW_TEST_DB")!));
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatCraftContext>();
        await db.Database.MigrateAsync();
        var tag = Guid.NewGuid().ToString("N");
        HttpClient Browser()
        {
            var client = api.CreateClient(new WebApplicationFactoryClientOptions
                { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
            client.DefaultRequestHeaders.Add("X-ChatCraft", "1");
            return client;
        }
        using var owner = Browser();
        using var other = Browser();
        using var invited = Browser();
        using var stale = Browser();
        var company = "Loja " + tag;
        try
        {
            using var signup = await RegisterAsync(owner, "owner" + tag, company);
            Assert.Equal(HttpStatusCode.Redirect, signup.StatusCode);
            stale.DefaultRequestHeaders.Add("Cookie", signup.Headers.GetValues("Set-Cookie")
                .Single(x => x.StartsWith("chatcraft.session=", StringComparison.Ordinal)).Split(';')[0]);
            Assert.Equal(HttpStatusCode.Redirect, (await RegisterAsync(other, "other" + tag, company)).StatusCode);
            var a = (await owner.GetFromJsonAsync<CompanyList>(Companies))!.ActiveId;
            var b = (await other.GetFromJsonAsync<CompanyList>(Companies))!.ActiveId;
            Assert.NotEqual(a, b);
            var account = new InstagramAccount(tag, "business", EConnectionStatus.Pending, 1, null, [], a);
            db.InstagramAccounts.Add(account);
            await db.SaveChangesAsync();
            var edit = new AutomationEditModel { AccountId = account.Id, Name = "Privada" };
            using var saved = await owner.PostAsJsonAsync(Rules, edit);
            saved.EnsureSuccessStatusCode();
            var id = await saved.Content.ReadFromJsonAsync<Guid>();
            Assert.Empty((await other.GetFromJsonAsync<PanelAccount[]>("/api/panel/accounts"))!);
            Assert.Empty((await other.GetFromJsonAsync<PanelRule[]>(Rules))!);
            Assert.Equal(HttpStatusCode.BadRequest, (await other.GetAsync($"/api/panel/media/{account.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await other.PostAsJsonAsync(Rules, edit)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await other.PostAsJsonAsync(Rules + "/pause",
                new PauseRuleRequest(account.Id, id, true))).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await other.PostAsJsonAsync(Companies + "/select", new IdRequest(a))).StatusCode);

            var invitation = await owner.PostAsJsonAsync(Companies + "/invite", new { });
            var code = (await invitation.Content.ReadFromJsonAsync<InviteResponse>())!.Code;
            Assert.Equal(HttpStatusCode.Redirect, (await RegisterAsync(invited, "guest" + tag, "", code)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await other.PostAsJsonAsync(Companies + "/join", new CompanyRequest("", code))).StatusCode);
            Assert.Equal(id, Assert.Single((await invited.GetFromJsonAsync<PanelRule[]>(Rules))!).Id);
            Assert.Equal(HttpStatusCode.BadRequest, (await invited.PostAsJsonAsync(Companies + "/invite", new { })).StatusCode);
            var guest = (await owner.GetFromJsonAsync<CompanyList>(Companies))!.Members.Single(x => !x.IsAdmin);
            Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync(Companies + "/remove", new IdRequest(guest.Id))).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await invited.GetAsync(Rules)).StatusCode);

            var created = await owner.PostAsJsonAsync(Companies + "/join", new CompanyRequest(company, ""));
            var newId = (await created.Content.ReadFromJsonAsync<IdRequest>())!.Id;
            Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync(Companies + "/select", new IdRequest(newId))).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await stale.GetAsync(Rules)).StatusCode);
            Assert.Empty((await owner.GetFromJsonAsync<PanelRule[]>(Rules))!);
            Assert.Equal(2, (await owner.GetFromJsonAsync<CompanyList>(Companies))!.Companies.Length);
        }
        finally
        {
            await db.InstagramAccounts.Where(x => x.MetaAccountId == tag).ExecuteDeleteAsync();
            await db.Companies.Where(x => x.Name == company).ExecuteDeleteAsync();
            await db.PanelUsers.Where(x => x.Username.EndsWith(tag)).ExecuteDeleteAsync();
        }
    }

    private static async Task<HttpResponseMessage> RegisterAsync(HttpClient browser, string username, string company, string invite = "")
    {
        const string path = "/auth/cadastro";
        var html = await browser.GetStringAsync(path);
        var token = Regex.Match(html, "name=__RequestVerificationToken value=\"([^\"]+)").Groups[1].Value;
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["username"] = username, ["password"] = "senha local de teste", ["company"] = company,
            ["invite"] = invite, ["__RequestVerificationToken"] = token
        });
        return await browser.PostAsync(path, form);
    }
}
