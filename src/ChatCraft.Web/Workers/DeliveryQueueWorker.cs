using System.Net.Http;
using System.Security.Cryptography;
using ChatCraft.Domain.Enums;
using ChatCraft.Application.Policies;
using ChatCraft.Domain.Models.Account;
using ChatCraft.Domain.Models.Automation;
using ChatCraft.Domain.Models.Delivery;
using ChatCraft.Domain.Models.Job;
using ChatCraft.Domain.Models.Tracking;
using ChatCraft.Infrastructure.Context;
using ChatCraft.Infrastructure.Meta;
using ChatCraft.Infrastructure.Queue;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ChatCraft.Web.Workers;

public sealed class DeliveryQueueWorker(IServiceScopeFactory scopeFactory, TimeProvider timeProvider,
    IOptions<WorkerOptions> workerOptions, ILogger<DeliveryQueueWorker> logger) : BackgroundService
{
    private readonly WorkerOptions _options = workerOptions.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var store = scope.ServiceProvider.GetRequiredService<PostgresJobStore>();
                var lease = await store.ReserveNextAsync(timeProvider.GetUtcNow(), TimeSpan.FromSeconds(Math.Clamp(_options.LeaseSeconds, 10, 600)), stoppingToken);
                if (lease is null)
                {
                    await Task.Delay(Math.Clamp(_options.PollMilliseconds, 200, 10000), stoppingToken);
                    continue;
                }
                await ProcessAsync(scope.ServiceProvider, lease, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error)
            {
                logger.LogError(error, "Falha interna ao processar fila ChatCraft.");
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
        }
    }

    private async Task ProcessAsync(IServiceProvider services, LeasedJob lease, CancellationToken ct)
    {
        var db = services.GetRequiredService<ChatCraftContext>();
        var meta = services.GetRequiredService<IMetaInstagramClient>();
        var protector = services.GetRequiredService<ICredentialProtector>();
        var tracking = services.GetRequiredService<TrackingTokenService>();
        var trackingOptions = services.GetRequiredService<IOptions<TrackingOptions>>().Value;
        var job = lease.Job;
        try
        {
            switch (job.Type)
            {
                case EJobType.Comment: await SendInitialReplyAsync(db, meta, protector, job, lease.LeaseVersion, ct); break;
                case EJobType.Interaction when job.ActionKey.StartsWith("interaction:", StringComparison.Ordinal): await ProcessInteractionAsync(db, meta, protector, services.GetRequiredService<MetaApiOptions>(), job, lease.LeaseVersion, ct); break;
                case EJobType.Interaction when job.ActionKey.StartsWith("follow:", StringComparison.Ordinal): await SendFollowPromptAsync(db, meta, protector, job, lease.LeaseVersion, ct); break;
                case EJobType.Material: await SendMaterialAsync(db, meta, protector, tracking, trackingOptions, job, lease.LeaseVersion, ct); break;
                case EJobType.Reminder: await SendReminderAsync(db, meta, protector, job, lease.LeaseVersion, ct); break;
                default: job.Fail(lease.LeaseVersion); await db.SaveChangesAsync(ct); break;
            }
        }
        catch (MetaApiException error)
        {
            var saved = false;
            if (error.StatusCode == 429 && job.AttemptCount < 5)
            {
                if (job.Type == EJobType.Reminder)
                {
                    await using var transaction = await db.Database.BeginTransactionAsync(CancellationToken.None);
                    var deliveryId = ParseDeliveryId(job.ActionKey, "reminder:");
                    var rows = await db.Deliveries.FromSqlInterpolated($"SELECT * FROM deliveries WHERE id = {deliveryId} AND account_id = {job.AccountId} FOR UPDATE").ToListAsync(CancellationToken.None);
                    rows.SingleOrDefault()?.ResetReminderDecisionForRetry();
                    job.Reschedule(lease.LeaseVersion, timeProvider.GetUtcNow().Add(RetryDelay(error, job.AttemptCount)));
                    await db.SaveChangesAsync(CancellationToken.None);
                    await transaction.CommitAsync(CancellationToken.None);
                    saved = true;
                }
                else job.Reschedule(lease.LeaseVersion, timeProvider.GetUtcNow().Add(RetryDelay(error, job.AttemptCount)));
            }
            else if (error.StatusCode >= 500 && job.DispatchStartedAtUtc is null && job.AttemptCount < 5)
                job.Reschedule(lease.LeaseVersion, timeProvider.GetUtcNow().Add(RetryDelay(null, job.AttemptCount)));
            else if (error.StatusCode >= 500 && job.DispatchStartedAtUtc is not null) job.MarkUncertain(lease.LeaseVersion);
            else job.Fail(lease.LeaseVersion);
            if (!saved) await db.SaveChangesAsync(CancellationToken.None);
            logger.LogWarning("Envio ChatCraft terminou com HTTP {StatusCode}; job {JobId}, tentativa {Attempt}.", error.StatusCode, job.Id, job.AttemptCount);
        }
        catch (HttpRequestException)
        {
            if (job.DispatchStartedAtUtc is null)
            {
                if (job.AttemptCount < 5) job.Reschedule(lease.LeaseVersion, timeProvider.GetUtcNow().Add(RetryDelay(null, job.AttemptCount)));
                else job.Fail(lease.LeaseVersion);
            }
            else job.MarkUncertain(lease.LeaseVersion);
            await db.SaveChangesAsync(CancellationToken.None);
            logger.LogWarning("Resultado externo incerto; job {JobId}, tentativa {Attempt}.", job.Id, job.AttemptCount);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            if (job.DispatchStartedAtUtc is null)
            {
                if (job.AttemptCount < 5) job.Reschedule(lease.LeaseVersion, timeProvider.GetUtcNow().Add(RetryDelay(null, job.AttemptCount)));
                else job.Fail(lease.LeaseVersion);
            }
            else job.MarkUncertain(lease.LeaseVersion);
            await db.SaveChangesAsync(CancellationToken.None);
            logger.LogWarning("Tempo limite; job {JobId}, tentativa {Attempt}, dispatch_started={DispatchStarted}.", job.Id, job.AttemptCount, job.DispatchStartedAtUtc is not null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (DbUpdateConcurrencyException)
        {
            logger.LogInformation("Job {JobId} perdeu o fencing da reserva; nenhum envio adicional foi feito.", job.Id);
        }
        catch (Exception error)
        {
            if (job.Status == EJobStatus.InProgress)
            {
                if (job.DispatchStartedAtUtc is null) job.Fail(lease.LeaseVersion);
                else job.MarkUncertain(lease.LeaseVersion);
                await db.SaveChangesAsync(CancellationToken.None);
            }
            logger.LogError(error, "Falha interna ao processar job {JobId}; estado do envio {SendState}.", job.Id,
                job.DispatchStartedAtUtc is null ? "não iniciado" : "incerto");
        }
    }

    private async Task SendInitialReplyAsync(ChatCraftContext db, IMetaInstagramClient meta, ICredentialProtector protector,
        QueueJob job, long leaseVersion, CancellationToken ct)
    {
        var deliveryId = ParseDeliveryId(job.ActionKey, "first:");
        var delivery = await db.Deliveries.SingleOrDefaultAsync(x => x.Id == deliveryId && x.AccountId == job.AccountId, ct);
        if (delivery is null || delivery.Status != DeliveryStatus.AwaitingInitialMessage || string.IsNullOrWhiteSpace(delivery.ExpectedIgsid))
        { job.Fail(leaseVersion); await db.SaveChangesAsync(ct); return; }
        var revision = await db.AutomationRevisions.SingleAsync(x => x.AccountId == job.AccountId && x.RuleId == delivery.RuleId && x.Revision == delivery.RuleRevision, ct);
        var account = await GetOperationalAccountAsync(db, protector, job.AccountId, timeProvider.GetUtcNow(), ct);
        if (account is null) { job.Fail(leaseVersion); await db.SaveChangesAsync(ct); return; }
        var token = account.AccessToken;
        var createdAt = await CallMetaAsync(db, account, () => meta.GetCommentCreatedAtAsync(delivery.CommentId, token, ct), ct);
        var now = timeProvider.GetUtcNow();
        if (createdAt is null || !MessagingWindowPolicy.EvaluateInitialReply(createdAt.Value, now).IsEligible)
        { delivery.Close(); job.Fail(leaseVersion); await db.SaveChangesAsync(ct); return; }
        delivery.SetCommentCreatedAt(createdAt.Value);
        if (!job.MarkDispatchStarted(leaseVersion, now)) return;
        var attempt = BeginAttempt(db, job, now);
        await db.SaveChangesAsync(ct);
        var messageId = await CallMetaAsync(db, account,
            () => meta.SendPrivateReplyAsync(account.Account.MetaAccountId, delivery.CommentId, revision.InitialMessage, token, ct), ct);
        if (string.IsNullOrWhiteSpace(messageId))
        { delivery.MarkUncertain(); job.MarkUncertain(leaseVersion); attempt.Complete(EAttemptOutcome.Uncertain, timeProvider.GetUtcNow()); }
        else
        { delivery.AcceptInitialMessage(timeProvider.GetUtcNow()); job.Complete(leaseVersion); attempt.ProviderMessageId = messageId; attempt.Complete(EAttemptOutcome.Success, timeProvider.GetUtcNow()); }
        await db.SaveChangesAsync(ct);
    }

    private async Task SendFollowPromptAsync(ChatCraftContext db, IMetaInstagramClient meta, ICredentialProtector protector,
        QueueJob job, long leaseVersion, CancellationToken ct)
    {
        var deliveryId = ParseDeliveryId(job.ActionKey, "follow:");
        var delivery = await db.Deliveries.Include(x => x.Contact).SingleOrDefaultAsync(x => x.Id == deliveryId && x.AccountId == job.AccountId, ct);
        var revision = delivery is null ? null : await db.AutomationRevisions.SingleOrDefaultAsync(x => x.AccountId == job.AccountId && x.RuleId == delivery.RuleId && x.Revision == delivery.RuleRevision, ct);
        var account = await GetOperationalAccountAsync(db, protector, job.AccountId, timeProvider.GetUtcNow(), ct);
        if (delivery?.Contact is null || revision is null || account is null || delivery.Status != DeliveryStatus.AwaitingFollow)
        { job.Fail(leaseVersion); await db.SaveChangesAsync(ct); return; }
        if (!MessagingWindowPolicy.EvaluateAfterInteraction(delivery.CommentCreatedAtUtc, delivery.Contact.LastInteractionAtUtc, timeProvider.GetUtcNow()).IsEligible)
        { delivery.Close(); job.Complete(leaseVersion); await db.SaveChangesAsync(ct); return; }
        await DispatchMessageAsync(db, meta, account, job, leaseVersion, delivery.Contact.Igsid, revision.FollowPrompt, ct);
    }

    private async Task ProcessInteractionAsync(ChatCraftContext db, IMetaInstagramClient meta, ICredentialProtector protector,
        MetaApiOptions metaOptions, QueueJob job, long leaseVersion, CancellationToken ct)
    {
        var interaction = job.InboundEventId is null ? null : await db.InboundEvents.OfType<ChatCraft.Domain.Models.Event.InteractionReceived>()
            .AsNoTracking().SingleOrDefaultAsync(x => x.Id == job.InboundEventId && x.AccountId == job.AccountId, ct);
        if (interaction?.OccurredAtUtc is null || string.IsNullOrWhiteSpace(interaction.SenderIdsId))
        { job.Complete(leaseVersion); await db.SaveChangesAsync(ct); return; }

        var normalizedText = KeywordNormalizer.Normalize(interaction.Text ?? string.Empty);
        var materialRequested = normalizedText == "quero"
            || metaOptions.QuickRepliesValidated && interaction.ReplyPayload == "CHATCRAFT_MATERIAL_REQUEST";
        var followConfirmed = normalizedText is "ja segui" or "ja segui sim"
            || metaOptions.QuickRepliesValidated && interaction.ReplyPayload == "CHATCRAFT_FOLLOW_CONFIRMED";
        var candidates = await db.Deliveries.AsNoTracking().Where(x => x.AccountId == job.AccountId && x.ExpectedIgsid == interaction.SenderIdsId
            && (x.Status == DeliveryStatus.AwaitingInteraction || x.Status == DeliveryStatus.AwaitingFollow)
            && x.InitialMessageAcceptedAtUtc != null).Take(2).ToListAsync(ct);
        if (candidates.Count != 1 || !candidates[0].CanAcceptInteraction(interaction.OccurredAtUtc.Value)
            || !MessagingWindowPolicy.EvaluateAfterInteraction(candidates[0].CommentCreatedAtUtc, interaction.OccurredAtUtc.Value, timeProvider.GetUtcNow()).IsEligible)
        { job.Complete(leaseVersion); await db.SaveChangesAsync(ct); return; }
        if (candidates[0].Status == DeliveryStatus.AwaitingInteraction && !materialRequested
            || candidates[0].Status == DeliveryStatus.AwaitingFollow && !followConfirmed)
        { job.Complete(leaseVersion); await db.SaveChangesAsync(ct); return; }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var rows = await db.Deliveries.FromSqlInterpolated($"SELECT * FROM deliveries WHERE id = {candidates[0].Id} FOR UPDATE").ToListAsync(ct);
        var delivery = rows.SingleOrDefault();
        if (delivery is null || !delivery.CanAcceptInteraction(interaction.OccurredAtUtc.Value)
            || delivery.Status == DeliveryStatus.AwaitingInteraction && !materialRequested
            || delivery.Status == DeliveryStatus.AwaitingFollow && !followConfirmed)
        { job.Complete(leaseVersion); await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); return; }
        var revision = await db.AutomationRevisions.SingleAsync(x => x.AccountId == job.AccountId && x.RuleId == delivery.RuleId && x.Revision == delivery.RuleRevision, ct);
        var occurredAt = interaction.OccurredAtUtc.Value.ToUniversalTime();
        var now = timeProvider.GetUtcNow();
        var contact = await db.Contacts.SingleOrDefaultAsync(x => x.AccountId == job.AccountId && x.Igsid == interaction.SenderIdsId, ct);
        if (contact is null) { contact = new Contact(job.AccountId, interaction.SenderIdsId, occurredAt); db.Contacts.Add(contact); }
        else contact.MarkInteraction(occurredAt);

        if (delivery.Status == DeliveryStatus.AwaitingInteraction)
        {
            delivery.RecordInteraction(contact.Id, occurredAt, revision.RequiresFollow);
            if (!revision.RequiresFollow)
                db.QueueJobs.Add(new QueueJob(job.AccountId, "material:" + delivery.Id.ToString("N"), EJobType.Material, EJobStatus.Queued, now, DateTimeOffset.MinValue, 0, 0, interaction.Id));
            else
            {
                var followerStatus = await LookupFollowerStatusAsync(db, meta, protector, metaOptions, job.AccountId, interaction.SenderIdsId, ct);
                if (followerStatus == MetaFollowerStatus.Following)
                {
                    delivery.ConfirmFollow();
                    db.QueueJobs.Add(new QueueJob(job.AccountId, "material:" + delivery.Id.ToString("N"), EJobType.Material, EJobStatus.Queued, now, DateTimeOffset.MinValue, 0, 0, interaction.Id));
                }
                else if (followerStatus == MetaFollowerStatus.NotFollowing)
                    db.QueueJobs.Add(new QueueJob(job.AccountId, "follow:" + delivery.Id.ToString("N"), EJobType.Interaction, EJobStatus.Queued, now, DateTimeOffset.MinValue, 0, 0, interaction.Id));
            }
        }
        else if (metaOptions.FollowerLookupValidated && delivery.TryStartFollowerRecheck())
        {
            var followerStatus = await LookupFollowerStatusAsync(db, meta, protector, metaOptions, job.AccountId, interaction.SenderIdsId, ct);
            if (followerStatus == MetaFollowerStatus.Following)
            {
                delivery.ConfirmFollow();
                db.QueueJobs.Add(new QueueJob(job.AccountId, "material:" + delivery.Id.ToString("N"), EJobType.Material, EJobStatus.Queued, now, DateTimeOffset.MinValue, 0, 0, interaction.Id));
            }
            else if (followerStatus == MetaFollowerStatus.NotFollowing && delivery.FollowerRecheckCount < 3)
                db.QueueJobs.Add(new QueueJob(job.AccountId, $"follow:{delivery.Id:N}:{interaction.Id:N}", EJobType.Interaction, EJobStatus.Queued, now, DateTimeOffset.MinValue, 0, 0, interaction.Id));
        }
        job.Complete(leaseVersion);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
    }

    private async Task<MetaFollowerStatus> LookupFollowerStatusAsync(ChatCraftContext db, IMetaInstagramClient meta,
        ICredentialProtector protector, MetaApiOptions metaOptions, Guid accountId, string igsid, CancellationToken ct)
    {
        if (!metaOptions.FollowerLookupValidated) return MetaFollowerStatus.Unavailable;
        var connected = await GetOperationalAccountAsync(db, protector, accountId, timeProvider.GetUtcNow(), ct);
        if (connected is null) return MetaFollowerStatus.Unavailable;
        try { return await CallMetaAsync(db, connected, () => meta.GetFollowerStatusAsync(igsid, connected.AccessToken, ct), ct); }
        catch (MetaApiException) { return MetaFollowerStatus.Unavailable; }
        catch (HttpRequestException) { return MetaFollowerStatus.Unavailable; }
    }

    private async Task SendMaterialAsync(ChatCraftContext db, IMetaInstagramClient meta, ICredentialProtector protector,
        TrackingTokenService tracking, TrackingOptions trackingOptions, QueueJob job, long leaseVersion, CancellationToken ct)
    {
        var deliveryId = ParseDeliveryId(job.ActionKey, "material:");
        var delivery = await db.Deliveries.Include(x => x.Contact).SingleOrDefaultAsync(x => x.Id == deliveryId && x.AccountId == job.AccountId, ct);
        var revision = delivery is null ? null : await db.AutomationRevisions.SingleOrDefaultAsync(x => x.AccountId == job.AccountId && x.RuleId == delivery.RuleId && x.Revision == delivery.RuleRevision, ct);
        var account = await GetOperationalAccountAsync(db, protector, job.AccountId, timeProvider.GetUtcNow(), ct);
        if (delivery?.Contact is null || revision is null || account is null || delivery.Status != DeliveryStatus.Ready)
        { job.Fail(leaseVersion); await db.SaveChangesAsync(ct); return; }
        if (!MessagingWindowPolicy.EvaluateAfterInteraction(delivery.CommentCreatedAtUtc, delivery.Contact.LastInteractionAtUtc, timeProvider.GetUtcNow()).IsEligible)
        { delivery.Close(); job.Complete(leaseVersion); await db.SaveChangesAsync(ct); return; }
        var trackedLink = await db.TrackedLinks.SingleOrDefaultAsync(x => x.DeliveryId == delivery.Id, ct);
        string publicUrl;
        if (trackedLink is null)
        {
            if (!Uri.TryCreate(trackingOptions.PublicBaseUrl, UriKind.Absolute, out var publicBase) || publicBase.Scheme != Uri.UriSchemeHttps)
            { job.Fail(leaseVersion); await db.SaveChangesAsync(ct); return; }
            var linkToken = tracking.Create();
            trackedLink = new TrackedLink(delivery.Id, linkToken.Hash, linkToken.EncryptedToken, revision.DestinationUrl, timeProvider.GetUtcNow().AddDays(30));
            db.TrackedLinks.Add(trackedLink);
            await db.SaveChangesAsync(ct);
            publicUrl = new Uri(publicBase.ToString().TrimEnd('/') + "/r/" + linkToken.Token).ToString();
        }
        else
        {
            var token = tracking.Unprotect(trackedLink.EncryptedToken);
            publicUrl = new Uri(new Uri(trackingOptions.PublicBaseUrl.TrimEnd('/') + "/"), "r/" + token).ToString();
        }
        var text = revision.DeliveryMessage.Contains("{link}", StringComparison.Ordinal)
            ? revision.DeliveryMessage.Replace("{link}", publicUrl, StringComparison.Ordinal)
            : revision.DeliveryMessage + " " + publicUrl;
        await DispatchMessageAsync(db, meta, account, job, leaseVersion, delivery.Contact.Igsid, text, ct,
            onAccepted: atUtc => { delivery.MarkMaterialSent(atUtc); if (revision.ReminderDelayMinutes > 0 && !string.IsNullOrWhiteSpace(revision.ReminderMessage)) db.QueueJobs.Add(new QueueJob(job.AccountId, "reminder:" + delivery.Id.ToString("N"), EJobType.Reminder, EJobStatus.Queued, atUtc.AddMinutes(revision.ReminderDelayMinutes), DateTimeOffset.MinValue, 0, 0, null)); });
    }

    private async Task SendReminderAsync(ChatCraftContext db, IMetaInstagramClient meta, ICredentialProtector protector,
        QueueJob job, long leaseVersion, CancellationToken ct)
    {
        var deliveryId = ParseDeliveryId(job.ActionKey, "reminder:");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var deliveries = await db.Deliveries.FromSqlInterpolated($"SELECT * FROM deliveries WHERE id = {deliveryId} AND account_id = {job.AccountId} FOR UPDATE").ToListAsync(ct);
        var delivery = deliveries.SingleOrDefault();
        if (delivery is null || delivery.Status != DeliveryStatus.Sent || delivery.FirstOpenedAtUtc is not null || !delivery.TryBeginReminder(timeProvider.GetUtcNow()))
        { job.Complete(leaseVersion); await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); return; }
        var contact = delivery.ContactId is null ? null : await db.Contacts.SingleOrDefaultAsync(x => x.Id == delivery.ContactId && x.AccountId == job.AccountId, ct);
        var revision = await db.AutomationRevisions.SingleAsync(x => x.AccountId == job.AccountId && x.RuleId == delivery.RuleId && x.Revision == delivery.RuleRevision, ct);
        var now = timeProvider.GetUtcNow();
        if (contact is null || !MessagingWindowPolicy.EvaluateAfterInteraction(delivery.CommentCreatedAtUtc, contact.LastInteractionAtUtc, now).IsEligible)
        { job.Complete(leaseVersion); await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); return; }
        var account = await GetOperationalAccountAsync(db, protector, job.AccountId, now, ct);
        if (account is null) { job.Fail(leaseVersion); await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); return; }
        if (!job.MarkDispatchStarted(leaseVersion, now)) { await transaction.RollbackAsync(ct); return; }
        var attempt = BeginAttempt(db, job, now);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        var messageId = await CallMetaAsync(db, account,
            () => meta.SendTextMessageAsync(account.Account.MetaAccountId, contact.Igsid, revision.ReminderMessage, account.AccessToken, ct), ct);
        if (string.IsNullOrWhiteSpace(messageId)) { job.MarkUncertain(leaseVersion); attempt.Complete(EAttemptOutcome.Uncertain, timeProvider.GetUtcNow()); }
        else { job.Complete(leaseVersion); attempt.ProviderMessageId = messageId; attempt.Complete(EAttemptOutcome.Success, timeProvider.GetUtcNow()); }
        await db.SaveChangesAsync(ct);
    }

    private async Task DispatchMessageAsync(ChatCraftContext db, IMetaInstagramClient meta,
        ConnectedAccount account, QueueJob job, long leaseVersion,
        string recipient, string text, CancellationToken ct, Action<DateTimeOffset>? onAccepted = null)
    {
        var now = timeProvider.GetUtcNow();
        if (!job.MarkDispatchStarted(leaseVersion, now)) return;
        var attempt = BeginAttempt(db, job, now);
        await db.SaveChangesAsync(ct);
        var messageId = await CallMetaAsync(db, account,
            () => meta.SendTextMessageAsync(account.Account.MetaAccountId, recipient, text, account.AccessToken, ct), ct);
        if (string.IsNullOrWhiteSpace(messageId)) { job.MarkUncertain(leaseVersion); attempt.Complete(EAttemptOutcome.Uncertain, timeProvider.GetUtcNow()); }
        else { onAccepted?.Invoke(timeProvider.GetUtcNow()); job.Complete(leaseVersion); attempt.ProviderMessageId = messageId; attempt.Complete(EAttemptOutcome.Success, timeProvider.GetUtcNow()); }
        await db.SaveChangesAsync(ct);
    }

    private async Task<ConnectedAccount?> GetOperationalAccountAsync(ChatCraftContext db, ICredentialProtector protector, Guid accountId, DateTimeOffset now, CancellationToken ct)
    {
        var account = await db.InstagramAccounts.Include(x => x.Credentials).SingleOrDefaultAsync(x => x.Id == accountId, ct);
        var credential = account?.Credentials.SingleOrDefault(x => x.Id == account.ActiveCredentialId);
        if (account?.Status != EConnectionStatus.Operational || credential is null) return null;
        if (!credential.IsUsableAt(now))
        {
            credential.Revoke(); account.RequireReconnect(); await db.SaveChangesAsync(ct); return null;
        }
        try { return new ConnectedAccount(account, credential, protector.Unprotect(credential.Ciphertext), account.Version); }
        catch (CryptographicException)
        {
            credential.Revoke(); account.RequireReconnect(); await db.SaveChangesAsync(ct); return null;
        }
    }

    private async Task<T> CallMetaAsync<T>(ChatCraftContext db, ConnectedAccount account, Func<Task<T>> operation, CancellationToken ct)
    {
        try { return await operation(); }
        catch (MetaApiException error) when (error.GraphErrorCode == 190 || error.StatusCode == StatusCodes.Status401Unauthorized)
        {
            if (account.Account.Version == account.VersionAtRequest
                && account.Account.ActiveCredentialId == account.Credential.Id
                && account.Account.Status == EConnectionStatus.Operational)
            {
                account.Credential.Revoke();
                account.Account.RequireReconnect();
                try { await db.SaveChangesAsync(ct); }
                catch (DbUpdateConcurrencyException concurrency)
                {
                    foreach (var entry in concurrency.Entries) entry.State = EntityState.Detached;
                    logger.LogInformation("Credencial renovada durante a chamada Meta; não será invalidada pela resposta antiga.");
                }
            }
            throw;
        }
    }

    private static JobAttempt BeginAttempt(ChatCraftContext db, QueueJob job, DateTimeOffset now)
    {
        var attempt = new JobAttempt(job.AttemptCount, now, null, null, null, job.Id);
        db.JobAttempts.Add(attempt);
        return attempt;
    }

    private static TimeSpan RetryDelay(MetaApiException? error, int attempt) => error?.RetryAfter is { } retryAfter
        ? TimeSpan.FromSeconds(Math.Clamp(retryAfter.TotalSeconds, 1, 3600))
        : TimeSpan.FromSeconds(Math.Min(300, 5 * Math.Pow(2, Math.Max(0, attempt - 1))));

    private sealed record ConnectedAccount(InstagramAccount Account, InstagramCredential Credential, string AccessToken, long VersionAtRequest);

    private static Guid ParseDeliveryId(string actionKey, string prefix) =>
        actionKey.StartsWith(prefix, StringComparison.Ordinal) && Guid.TryParseExact(actionKey[prefix.Length..].Split(':', 2)[0], "N", out var id)
            ? id : throw new InvalidOperationException("Ação de fila inválida.");

}
