using ChatCraft.Domain.Enums;
using ChatCraft.Domain.Models.Account;
using ChatCraft.Domain.Models.Job;
using ChatCraft.Infrastructure.Context;
using ChatCraft.Infrastructure.Queue;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace ChatCraft.Domain.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PostgresQueueGroup
{
    public const string Name = "Postgres queue integration";
}

[Collection(PostgresQueueGroup.Name)]
public sealed class PostgresQueueTests
{
    private const string ConnectionVariable = "CHATCRAFT_QUEUE_TEST_DB";

    [PostgresQueueFact]
    public async Task ConcurrentReservationsFromSeparateContextsLeaseTheSameJobOnlyOnce()
    {
        var connectionString = GetConnectionString();
        var now = DateTimeOffset.UtcNow;
        var (accountId, jobId) = await CreateQueuedJobAsync(connectionString, now);

        try
        {
            await using var firstContext = CreateContext(connectionString);
            await using var secondContext = CreateContext(connectionString);
            var firstStore = new PostgresJobStore(firstContext);
            var secondStore = new PostgresJobStore(secondContext);

            var reservations = await Task.WhenAll(
                firstStore.ReserveNextAsync(now, TimeSpan.FromMinutes(1), CancellationToken.None),
                secondStore.ReserveNextAsync(now, TimeSpan.FromMinutes(1), CancellationToken.None));

            var winner = Assert.Single(reservations, reservation => reservation is not null);
            Assert.Equal(jobId, winner!.Job.Id);
        }
        finally
        {
            await DeleteTestDataAsync(connectionString, accountId);
        }
    }

    [PostgresQueueFact]
    public async Task ExpiredReservationWithoutDispatchStartCanBeReservedAgain()
    {
        var connectionString = GetConnectionString();
        var now = DateTimeOffset.UtcNow;
        var (accountId, jobId) = await CreateQueuedJobAsync(connectionString, now);

        try
        {
            await using var firstContext = CreateContext(connectionString);
            var firstLease = await new PostgresJobStore(firstContext)
                .ReserveNextAsync(now, TimeSpan.FromSeconds(5), CancellationToken.None);

            Assert.NotNull(firstLease);
            Assert.Equal(jobId, firstLease.Job.Id);

            await using var recoveryContext = CreateContext(connectionString);
            var recoveredLease = await new PostgresJobStore(recoveryContext)
                .ReserveNextAsync(now.AddSeconds(6), TimeSpan.FromSeconds(5), CancellationToken.None);

            Assert.NotNull(recoveredLease);
            Assert.Equal(jobId, recoveredLease.Job.Id);
            Assert.Equal(firstLease.LeaseVersion + 1, recoveredLease.LeaseVersion);
            Assert.Equal(2, recoveredLease.Job.AttemptCount);
            Assert.Null(recoveredLease.Job.DispatchStartedAtUtc);
        }
        finally
        {
            await DeleteTestDataAsync(connectionString, accountId);
        }
    }

    [PostgresQueueFact]
    public async Task ExpiredReservationAfterDispatchStartBecomesUncertainAndIsNotReservedAgain()
    {
        var connectionString = GetConnectionString();
        var now = DateTimeOffset.UtcNow;
        var (accountId, jobId) = await CreateQueuedJobAsync(connectionString, now);

        try
        {
            await using (var firstContext = CreateContext(connectionString))
            {
                var lease = await new PostgresJobStore(firstContext)
                    .ReserveNextAsync(now, TimeSpan.FromSeconds(5), CancellationToken.None);

                Assert.NotNull(lease);
                Assert.Equal(jobId, lease.Job.Id);
                Assert.True(lease.Job.MarkDispatchStarted(lease.LeaseVersion, now.AddSeconds(1)));
                await firstContext.SaveChangesAsync();
            }

            await using (var recoveryContext = CreateContext(connectionString))
            {
                var recoveredLease = await new PostgresJobStore(recoveryContext)
                    .ReserveNextAsync(now.AddSeconds(6), TimeSpan.FromSeconds(5), CancellationToken.None);

                Assert.Null(recoveredLease);
            }

            await using var verificationContext = CreateContext(connectionString);
            var job = await verificationContext.QueueJobs.SingleAsync(x => x.Id == jobId);
            Assert.Equal(EJobStatus.Uncertain, job.Status);
            Assert.Equal(1, job.AttemptCount);
        }
        finally
        {
            await DeleteTestDataAsync(connectionString, accountId);
        }
    }

    private static string GetConnectionString()
    {
        var connectionString = Environment.GetEnvironmentVariable(ConnectionVariable);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw Xunit.Sdk.SkipException.ForSkip($"Set {ConnectionVariable} to the dedicated local PostgreSQL test database to run this integration test.");
        }

        var parsed = new NpgsqlConnectionStringBuilder(connectionString);
        // Keep opt-in integration tests confined to a local, dedicated test database.
        if (parsed.Host is not ("127.0.0.1" or "localhost" or "::1") || parsed.Database != "chatcraft_e2e")
        {
            throw new InvalidOperationException($"{ConnectionVariable} must point to a loopback host and the dedicated chatcraft_e2e database.");
        }

        return connectionString;
    }

    private static ChatCraftContext CreateContext(string connectionString)
    {
        var options = DbContextExtensions.ConfigureDbContext(new DbContextOptionsBuilder(), connectionString).Options;
        return new ChatCraftContext(options);
    }

    private static async Task<(Guid AccountId, Guid JobId)> CreateQueuedJobAsync(string connectionString, DateTimeOffset now)
    {
        await using var db = CreateContext(connectionString);
        await db.Database.MigrateAsync();

        var account = new InstagramAccount($"queue-test-{Guid.NewGuid():N}", "queue-test-business", EConnectionStatus.Pending, 0, null, []);
        var job = new QueueJob(account.Id, $"queue-test-{Guid.NewGuid():N}", EJobType.Material, EJobStatus.Queued,
            now, now, 0, 0, null);
        db.InstagramAccounts.Add(account);
        db.QueueJobs.Add(job);
        await db.SaveChangesAsync();
        return (account.Id, job.Id);
    }

    private static async Task DeleteTestDataAsync(string connectionString, Guid accountId)
    {
        await using var db = CreateContext(connectionString);
        await db.QueueJobs.Where(x => x.AccountId == accountId).ExecuteDeleteAsync();
        await db.InstagramAccounts.Where(x => x.Id == accountId).ExecuteDeleteAsync();
    }
}

public sealed class PostgresQueueFactAttribute : FactAttribute
{
    public PostgresQueueFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CHATCRAFT_QUEUE_TEST_DB")))
        {
            Skip = "Set CHATCRAFT_QUEUE_TEST_DB to the dedicated local PostgreSQL test database.";
        }
    }
}
