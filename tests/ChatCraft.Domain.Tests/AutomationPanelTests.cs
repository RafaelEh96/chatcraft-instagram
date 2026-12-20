using ChatCraft.Application.Panel;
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
public sealed class AutomationPanelTests
{
    [Fact]
    public async Task InactiveSessionBlocksEveryOperationBeforeResolvingServices()
    {
        await using var provider = new ServiceCollection().BuildServiceProvider();
        var panel = new AutomationPanelBff(new Session(), provider.GetRequiredService<IServiceScopeFactory>(), new(false));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => panel.GetAccountsAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => panel.GetRulesAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => panel.GetMediaAsync(Guid.Empty));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => panel.SaveAsync(new()));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => panel.SetPausedAsync(Guid.Empty, Guid.Empty, true));
    }

    [PostgresFlowFact]
    public async Task PanelPersistsRevisionsRejectsStaleEditsAndRechecksSession()
    {
        var connection = Environment.GetEnvironmentVariable("CHATCRAFT_FLOW_TEST_DB")!;
        var session = new Session { Active = true };
        await using var factory = new WebApplicationFactory<ChatCraft.Application.ApiProgram>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:ChatCraft", connection);
            builder.ConfigureServices(services => services.AddSingleton<IOperatorSession>(session)
                .AddSingleton<ChatCraft.Repository.Panel.IPanelOwner>(session));
        });
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatCraftContext>();
        await db.Database.MigrateAsync();
        var account = new InstagramAccount($"panel-{Guid.NewGuid():N}", "panel-business",
            EConnectionStatus.Pending, 1, null, []);
        db.InstagramAccounts.Add(account);
        await db.SaveChangesAsync();
        try
        {
            var panel = scope.ServiceProvider.GetRequiredService<AutomationPanelBff>();
            Assert.Contains(await panel.GetAccountsAsync(), x => x.Id == account.Id && !x.HasUsableCredential);
            Assert.True((await panel.GetMediaAsync(account.Id)).NeedsReconnect);
            var model = new AutomationEditModel { AccountId = account.Id, Name = "Teste", DestinationUrl = "http://example.com" };
            await Assert.ThrowsAsync<PanelOperationException>(() => panel.SaveAsync(model));
            model.DestinationUrl = "https://example.com";
            var id = await panel.SaveAsync(model);
            model.RuleId = id;
            model.ExpectedRevision = 1;
            model.Name = "Editada";
            await panel.SaveAsync(model);
            await Assert.ThrowsAsync<PanelOperationException>(() => panel.SaveAsync(model));
            await panel.SetPausedAsync(account.Id, id, true);
            var rule = Assert.Single(await panel.GetRulesAsync(), x => x.Id == id);
            Assert.Equal(2, rule.CurrentRevision);
            Assert.Equal("Editada", rule.Name);
            Assert.False(rule.IsEnabled);
            session.Active = false;
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => panel.SetPausedAsync(account.Id, id, false));
        }
        finally
        {
            await db.InstagramAccounts.Where(x => x.Id == account.Id).ExecuteDeleteAsync();
        }
    }

    private sealed class Session : IOperatorSession, ChatCraft.Repository.Panel.IPanelOwner
    {
        public Guid CompanyId => Company.LegacyId;
        public bool Active { get; set; }
        public Task<bool> IsActiveAsync() => Task.FromResult(Active);
    }
}
