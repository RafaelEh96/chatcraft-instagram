using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ChatCraft.Domain.Enums;
using ChatCraft.Domain.Models.Account;
using ChatCraft.Domain.Models.Automation;
using ChatCraft.Domain.Models.Delivery;
using ChatCraft.Infrastructure.Context;
using ChatCraft.Infrastructure.Meta;
using ChatCraft.Application;
using ChatCraft.Workers;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Xunit;

namespace ChatCraft.Domain.Tests;

public sealed class PostgresWebhookFlowTests
{
    [PostgresFlowFact]
    public async Task DuplicateCommentThenExplicitReplyAndClickSuppressesReminder()
    {
        var connectionString = Environment.GetEnvironmentVariable("CHATCRAFT_FLOW_TEST_DB")!;
        var meta = new FakeMetaClient();
        await MigrateAsync(connectionString);
        var keyRing = Directory.CreateTempSubdirectory("chatcraft-flow-");
        try
        {
            await RunFlowAsync(connectionString, meta, keyRing.FullName);
        }
        finally
        {
            keyRing.Delete(recursive: true);
        }
    }

    private static async Task RunFlowAsync(string connectionString, FakeMetaClient meta, string keyPath)
    {
        var settings = new Dictionary<string, string>
        {
            ["ConnectionStrings:ChatCraft"] = connectionString,
            ["DataProtection:KeyPath"] = keyPath,
            ["Meta:AppSecret"] = "flow-test-secret",
            ["Meta:GraphApiVersion"] = "v24.0",
            ["Tracking:PublicBaseUrl"] = "https://chatcraft.test",
            ["Worker:Enabled"] = "true",
            ["Worker:PollMilliseconds"] = "200",
            ["Worker:LeaseSeconds"] = "10"
        };
        void ReplaceMeta(IServiceCollection services)
        {
            services.RemoveAll<IMetaInstagramClient>();
            services.AddSingleton<IMetaInstagramClient>(meta);
        }

        await using var factory = new WebApplicationFactory<ApiProgram>().WithWebHostBuilder(builder =>
        {
            foreach (var (key, value) in settings) builder.UseSetting(key, value);
            builder.ConfigureServices(ReplaceMeta);
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

        Guid accountId;
        Guid ruleId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ChatCraftContext>();
            var protector = scope.ServiceProvider.GetRequiredService<ICredentialProtector>();
            var account = new InstagramAccount("flow-account-" + Guid.NewGuid().ToString("N"), "flow-business",
                EConnectionStatus.Pending, 1, null, []);
            var credential = new InstagramCredential(account.Id, protector.Protect("test-access-token"), ETokenKind.System,
                null, ECredentialStatus.Inactive);
            account.AddCredential(credential);
            account.MarkOperational(credential.Id);
            var revisionId = Guid.CreateVersion7();
            var revision = new AutomationRevision(revisionId, account.Id, 1, [" cafe "], [], DateTimeOffset.UtcNow,
                "Responda para receber o material.", "", false, "", "Seu material: {link}",
                "https://example.com/flow-material", "Você conseguiu acessar?", 1);
            var rule = new AutomationRule(revisionId, account.Id, "Fluxo de teste", true, DateTimeOffset.UtcNow, revision);
            db.InstagramAccounts.Add(account);
            db.AutomationRules.Add(rule);
            await db.SaveChangesAsync();
            accountId = account.Id;
            ruleId = rule.Id;
        }

        var metaAccountId = await GetMetaAccountId(factory, accountId);
        var commentPayload = JsonSerializer.Serialize(new
        {
            @object = "instagram",
            entry = new[] { new { id = metaAccountId, time = 1790000000, changes = new[] { new
            { field = "comments", value = new { id = "flow-comment-1", media = new { id = "flow-media-1" }, from = new { id = "flow-igsid-1" }, text = "quero CAFÉ" } } } } }
        });
        var commentBytes = Encoding.UTF8.GetBytes(commentPayload);
        var commentSignature = Sign(commentBytes, "flow-test-secret");
        var first = await SendWebhook(client, commentBytes, commentSignature);
        var duplicate = await SendWebhook(client, commentBytes, commentSignature);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, duplicate.StatusCode);
        Assert.Equal(0, meta.PrivateReplyCount);

        var workerBuilder = WorkerProgram.CreateBuilder(settings.Select(pair => $"--{pair.Key}={pair.Value}").ToArray());
        ReplaceMeta(workerBuilder.Services);
        using var worker = workerBuilder.Build();
        await worker.StartAsync();
        try
        {
            await VerifyDeliveryAsync(factory, client, meta, accountId, ruleId, metaAccountId);
        }
        finally
        {
            await worker.StopAsync(TimeSpan.FromSeconds(10));
        }
    }

    private static async Task VerifyDeliveryAsync(WebApplicationFactory<ApiProgram> factory, HttpClient client,
        FakeMetaClient meta, Guid accountId, Guid ruleId, string metaAccountId)
    {
        await meta.PrivateReplySent.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await WaitUntilAsync(async () =>
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ChatCraftContext>();
            return await db.Deliveries.AnyAsync(x => x.AccountId == accountId && x.CommentId == "flow-comment-1"
                && x.Status == DeliveryStatus.AwaitingInteraction && x.InitialMessageAcceptedAtUtc != null);
        }, TimeSpan.FromSeconds(10));

        var invalidInteraction = JsonSerializer.Serialize(new
        {
            @object = "instagram",
            entry = new[] { new { id = metaAccountId, time = 1790000001, messaging = new[] { new
            { sender = new { id = "flow-igsid-1" }, timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), message = new { mid = "flow-message-no-action", text = "oi" } } } } }
        });
        var invalidBytes = Encoding.UTF8.GetBytes(invalidInteraction);
        Assert.Equal(HttpStatusCode.OK, (await SendWebhook(client, invalidBytes, Sign(invalidBytes, "flow-test-secret"))).StatusCode);
        await WaitUntilAsync(async () =>
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ChatCraftContext>();
            var eventIds = db.InboundEvents.OfType<ChatCraft.Domain.Models.Event.InteractionReceived>()
                .Where(x => x.AccountId == accountId && x.RelatedMessageId == "flow-message-no-action").Select(x => x.Id);
            return await db.QueueJobs.AnyAsync(x => eventIds.Contains(x.InboundEventId!.Value) && x.Status == EJobStatus.Completed);
        }, TimeSpan.FromSeconds(10));
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ChatCraftContext>();
            Assert.False(await db.Contacts.AnyAsync(x => x.AccountId == accountId && x.Igsid == "flow-igsid-1"));
        }

        DateTimeOffset acceptedAt;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ChatCraftContext>();
            acceptedAt = (await db.Deliveries.SingleAsync(x => x.AccountId == accountId && x.CommentId == "flow-comment-1")).InitialMessageAcceptedAtUtc!.Value;
        }
        var occurredAt = acceptedAt.AddMilliseconds(20).ToUnixTimeMilliseconds();
        var interactionPayload = JsonSerializer.Serialize(new
        {
            @object = "instagram",
            entry = new[] { new { id = metaAccountId, time = 1790000001, messaging = new[] { new
            { sender = new { id = "flow-igsid-1" }, timestamp = occurredAt, message = new { mid = "flow-message-1", text = "QUERO" } } } } }
        });
        var interactionBytes = Encoding.UTF8.GetBytes(interactionPayload);
        var interactionResponse = await SendWebhook(client, interactionBytes, Sign(interactionBytes, "flow-test-secret"));
        Assert.Equal(HttpStatusCode.OK, interactionResponse.StatusCode);
        try { await meta.MaterialSent.Task.WaitAsync(TimeSpan.FromSeconds(10)); }
        catch (TimeoutException)
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ChatCraftContext>();
            var deliveryState = await db.Deliveries.Select(x => new { x.Status, x.InitialMessageAcceptedAtUtc, x.InteractionAtUtc, x.FollowerRecheckCount }).ToListAsync();
            var jobState = await db.QueueJobs.Select(x => new { x.ActionKey, x.Status, x.AttemptCount, x.DispatchStartedAtUtc }).ToListAsync();
            Assert.Fail($"Fluxo sem material. Entregas: {JsonSerializer.Serialize(deliveryState)}; jobs: {JsonSerializer.Serialize(jobState)}");
        }

        await WaitUntilAsync(async () =>
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ChatCraftContext>();
            return await db.Deliveries.AnyAsync(x => x.AccountId == accountId && x.CommentId == "flow-comment-1" && x.Status == DeliveryStatus.Sent)
                && await db.TrackedLinks.AnyAsync(x => x.DeliveryId == db.Deliveries.Where(d => d.AccountId == accountId && d.CommentId == "flow-comment-1").Select(d => d.Id).FirstOrDefault());
        }, TimeSpan.FromSeconds(10));

        string token;
        Guid deliveryId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ChatCraftContext>();
            var delivery = await db.Deliveries.SingleAsync(x => x.AccountId == accountId && x.CommentId == "flow-comment-1");
            Assert.Equal(ruleId, delivery.RuleId);
            Assert.Equal(DeliveryStatus.Sent, delivery.Status);
            deliveryId = delivery.Id;
            var link = await db.TrackedLinks.SingleAsync(x => x.DeliveryId == delivery.Id);
            var tracking = scope.ServiceProvider.GetRequiredService<TrackingTokenService>();
            token = tracking.Unprotect(link.EncryptedToken);
        }

        var click = await client.GetAsync("/r/" + token);
        Assert.Equal(HttpStatusCode.Redirect, click.StatusCode);
        Assert.Equal("https://example.com/flow-material", click.Headers.Location!.ToString());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ChatCraftContext>();
            Assert.NotNull((await db.Deliveries.SingleAsync(x => x.Id == deliveryId)).FirstOpenedAtUtc);
            var reminderDueAt = await db.QueueJobs.Where(x => x.ActionKey == "reminder:" + deliveryId.ToString("N")).Select(x => x.DueAtUtc).SingleAsync();
            Assert.True(reminderDueAt > DateTimeOffset.UtcNow);
        }

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ChatCraftContext>();
            await db.Database.ExecuteSqlAsync($"UPDATE queue_jobs SET due_at_utc = {DateTimeOffset.UtcNow.AddSeconds(-1)} WHERE action_key = {"reminder:" + deliveryId.ToString("N")}");
        }
        await WaitUntilAsync(async () =>
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ChatCraftContext>();
            return await db.QueueJobs.AnyAsync(x => x.ActionKey == "reminder:" + deliveryId.ToString("N") && x.Status == EJobStatus.Completed);
        }, TimeSpan.FromSeconds(10));
        Assert.Equal(1, meta.PrivateReplyCount);
        Assert.Single(meta.TextMessages);
        Assert.Contains("/r/", meta.TextMessages.Single());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ChatCraftContext>();
            var delivery = await db.Deliveries.SingleAsync(x => x.Id == deliveryId);
            Assert.NotNull(delivery.FirstOpenedAtUtc);
            Assert.Null(delivery.ReminderDecisionAtUtc);
        }
    }

    private static async Task MigrateAsync(string connectionString)
    {
        var options = new DbContextOptionsBuilder<ChatCraftContext>().UseNpgsql(connectionString).UseSnakeCaseNamingConvention().Options;
        await using var db = new ChatCraftContext(options);
        await db.Database.MigrateAsync();
        await db.Database.ExecuteSqlRawAsync("TRUNCATE TABLE job_attempts, link_opens, tracked_links, deliveries, contacts, automation_revisions, automation_rules, queue_jobs, inbox_events, oauth_states, instagram_credentials, instagram_accounts CASCADE");
    }

    private static async Task<string> GetMetaAccountId(WebApplicationFactory<ApiProgram> factory, Guid accountId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatCraftContext>();
        return (await db.InstagramAccounts.SingleAsync(x => x.Id == accountId)).MetaAccountId;
    }

    private static async Task<HttpResponseMessage> SendWebhook(HttpClient client, byte[] body, string signature)
    {
        var content = new ByteArrayContent(body);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/meta/instagram") { Content = content };
        request.Headers.Add("X-Hub-Signature-256", signature);
        return await client.SendAsync(request);
    }

    private static string Sign(byte[] body, string secret) => "sha256=" + Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body));

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, TimeSpan timeout)
    {
        var stopAt = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < stopAt)
        {
            if (await condition()) return;
            await Task.Delay(100);
        }
        Assert.Fail("O fluxo de fila não atingiu o estado esperado no prazo.");
    }

    private sealed class FakeMetaClient : IMetaInstagramClient
    {
        private int _privateReplyCount;
        public int PrivateReplyCount => Volatile.Read(ref _privateReplyCount);
        public ConcurrentQueue<string> TextMessages { get; } = new();
        public TaskCompletionSource<string> PrivateReplySent { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<string> MaterialSent { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<MetaAccessToken> ExchangeCodeAsync(string code, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string> GetClientBusinessIdAsync(string token, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<MetaInstagramAsset>> GetAssignedInstagramAccountsAsync(string token, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task SubscribeAccountAsync(string accountId, string token, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<DateTimeOffset?> GetCommentCreatedAtAsync(string commentId, string token, CancellationToken cancellationToken) => Task.FromResult<DateTimeOffset?>(DateTimeOffset.UtcNow.AddDays(-1));
        public Task<MetaFollowerStatus> GetFollowerStatusAsync(string igsid, string token, CancellationToken cancellationToken) => Task.FromResult(MetaFollowerStatus.Unavailable);

        public Task<string> SendPrivateReplyAsync(string accountId, string commentId, string text, string token, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _privateReplyCount);
            PrivateReplySent.TrySetResult("private-message-1");
            return Task.FromResult("private-message-1");
        }

        public Task<string> SendTextMessageAsync(string accountId, string recipientIgsid, string text, string token, CancellationToken cancellationToken)
        {
            TextMessages.Enqueue(text);
            MaterialSent.TrySetResult("material-message-1");
            return Task.FromResult("material-message-1");
        }
    }
}

public sealed class PostgresFlowFactAttribute : FactAttribute
{
    public PostgresFlowFactAttribute()
    {
        var connectionString = Environment.GetEnvironmentVariable("CHATCRAFT_FLOW_TEST_DB");
        if (!IsSafeDisposableDatabase(connectionString))
            Skip = "Configure CHATCRAFT_FLOW_TEST_DB com banco PostgreSQL loopback chamado chatcraft_flow_e2e ou terminado em _e2e.";
    }

    private static bool IsSafeDisposableDatabase(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString)) return false;
        try
        {
            var settings = new NpgsqlConnectionStringBuilder(connectionString);
            var loopback = (settings.Host ?? "").Equals("localhost", StringComparison.OrdinalIgnoreCase)
                || IPAddress.TryParse(settings.Host, out var address) && IPAddress.IsLoopback(address);
            var database = settings.Database ?? "";
            return loopback && (database.Equals("chatcraft_flow_e2e", StringComparison.Ordinal)
                || database.EndsWith("_e2e", StringComparison.Ordinal));
        }
        catch (ArgumentException) { return false; }
    }
}
