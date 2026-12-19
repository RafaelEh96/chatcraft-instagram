using System.Security.Cryptography;
using ChatCraft.Domain.Enums;
using ChatCraft.Domain.Models.Account;
using ChatCraft.Domain.Models.Automation;
using ChatCraft.Domain.Models.Delivery;
using ChatCraft.Domain.Models.Job;
using ChatCraft.Domain.Models.Tracking;
using ChatCraft.Infrastructure.Meta;
using ChatCraft.Repository;
using ChatCraft.Service.Policies;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ChatCraft.Service;

public sealed partial class DeliveryService(IJobStore jobs, IDeliveryRepository repository, IMetaInstagramClient meta,
    ICredentialProtector protector, TrackingTokenService tracking, IOptions<TrackingOptions> options,
    MetaApiOptions metaOptions, TimeProvider timeProvider, ILogger<DeliveryService> logger)
{
    public async Task<bool> ProcessNextAsync(TimeSpan leaseDuration, CancellationToken ct)
    {
        var lease = await jobs.ReserveNextAsync(timeProvider.GetUtcNow(), leaseDuration, ct);
        if (lease is null) return false;
        await ProcessAsync(lease, ct);
        return true;
    }

    private async Task ProcessAsync(LeasedJob lease, CancellationToken ct)
    {
        var job = lease.Job;
        try
        {
            switch (job.Type)
            {
                case EJobType.Comment: await SendInitialReplyAsync(job, lease.LeaseVersion, ct); break;
                case EJobType.Interaction when job.ActionKey.StartsWith("interaction:", StringComparison.Ordinal): await ProcessInteractionAsync(job, lease.LeaseVersion, ct); break;
                case EJobType.Interaction when job.ActionKey.StartsWith("follow:", StringComparison.Ordinal): await SendFollowPromptAsync(job, lease.LeaseVersion, ct); break;
                case EJobType.Material: await SendMaterialAsync(job, lease.LeaseVersion, ct); break;
                case EJobType.Reminder: await SendReminderAsync(job, lease.LeaseVersion, ct); break;
                default: job.Fail(lease.LeaseVersion); await repository.SaveChangesAsync(ct); break;
            }
        }
        catch (MetaApiException error)
        {
            var saved = false;
            if (error.StatusCode == 429 && job.AttemptCount < 5)
            {
                if (job.Type == EJobType.Reminder)
                {
                    await using var transaction = await repository.BeginTransactionAsync(CancellationToken.None);
                    var deliveryId = ParseDeliveryId(job.ActionKey, "reminder:");
                    var delivery = await repository.LockAsync(job.AccountId, deliveryId, CancellationToken.None);
                    delivery?.ResetReminderDecisionForRetry();
                    job.Reschedule(lease.LeaseVersion, timeProvider.GetUtcNow().Add(RetryDelay(error, job.AttemptCount)));
                    await repository.SaveChangesAsync(CancellationToken.None);
                    await transaction.CommitAsync(CancellationToken.None);
                    saved = true;
                }
                else job.Reschedule(lease.LeaseVersion, timeProvider.GetUtcNow().Add(RetryDelay(error, job.AttemptCount)));
            }
            else if (error.StatusCode >= 500 && job.DispatchStartedAtUtc is null && job.AttemptCount < 5)
                job.Reschedule(lease.LeaseVersion, timeProvider.GetUtcNow().Add(RetryDelay(null, job.AttemptCount)));
            else if (error.StatusCode >= 500 && job.DispatchStartedAtUtc is not null) job.MarkUncertain(lease.LeaseVersion);
            else job.Fail(lease.LeaseVersion);
            if (!saved) await repository.SaveChangesAsync(CancellationToken.None);
            MetaFailed(logger, error.StatusCode, job.Id, job.AttemptCount);
        }
        catch (Exception error) when (error is HttpRequestException ||
            error is OperationCanceledException && !ct.IsCancellationRequested)
        {
            if (job.DispatchStartedAtUtc is not null) job.MarkUncertain(lease.LeaseVersion);
            else if (job.AttemptCount < 5)
                job.Reschedule(lease.LeaseVersion, timeProvider.GetUtcNow().Add(RetryDelay(null, job.AttemptCount)));
            else job.Fail(lease.LeaseVersion);

            await repository.SaveChangesAsync(CancellationToken.None);
            TransportFailed(logger, error.GetType().Name, job.Id, job.AttemptCount, job.DispatchStartedAtUtc is not null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (DeliveryConcurrencyException)
        {
            LeaseLost(logger, job.Id);
        }
        catch (Exception error)
        {
            if (job.Status == EJobStatus.InProgress)
            {
                if (job.DispatchStartedAtUtc is null) job.Fail(lease.LeaseVersion);
                else job.MarkUncertain(lease.LeaseVersion);
                await repository.SaveChangesAsync(CancellationToken.None);
            }
            ProcessingFailed(logger, error, job.Id,
                job.DispatchStartedAtUtc is null ? "não iniciado" : "incerto");
        }
    }

    private async Task SendInitialReplyAsync(QueueJob job, long leaseVersion, CancellationToken ct)
    {
        var deliveryId = ParseDeliveryId(job.ActionKey, "first:");
        var delivery = await repository.FindAsync(job.AccountId, deliveryId, ct);
        if (delivery is null || delivery.Status != DeliveryStatus.AwaitingInitialMessage || string.IsNullOrWhiteSpace(delivery.ExpectedIgsid))
        { job.Fail(leaseVersion); await repository.SaveChangesAsync(ct); return; }
        var revision = await repository.FindRevisionAsync(delivery, ct)
            ?? throw new InvalidOperationException("Revisão da entrega ausente.");
        var account = await GetOperationalAccountAsync(job.AccountId, timeProvider.GetUtcNow(), ct);
        if (account is null) { job.Fail(leaseVersion); await repository.SaveChangesAsync(ct); return; }
        var token = account.AccessToken;
        var createdAt = await CallMetaAsync(account, () => meta.GetCommentCreatedAtAsync(delivery.CommentId, token, ct), ct);
        var now = timeProvider.GetUtcNow();
        if (createdAt is null || !MessagingWindowPolicy.EvaluateInitialReply(createdAt.Value, now).IsEligible)
        { delivery.Close(); job.Fail(leaseVersion); await repository.SaveChangesAsync(ct); return; }
        delivery.SetCommentCreatedAt(createdAt.Value);
        if (!job.MarkDispatchStarted(leaseVersion, now)) return;
        var attempt = BeginAttempt(job, now);
        await repository.SaveChangesAsync(ct);
        var messageId = await CallMetaAsync(account,
            () => meta.SendPrivateReplyAsync(account.Account.MetaAccountId, delivery.CommentId, revision.InitialMessage, token, ct), ct);
        if (string.IsNullOrWhiteSpace(messageId))
        { delivery.MarkUncertain(); job.MarkUncertain(leaseVersion); attempt.Complete(EAttemptOutcome.Uncertain, timeProvider.GetUtcNow()); }
        else
        { delivery.AcceptInitialMessage(timeProvider.GetUtcNow()); job.Complete(leaseVersion); attempt.ProviderMessageId = messageId; attempt.Complete(EAttemptOutcome.Success, timeProvider.GetUtcNow()); }
        await repository.SaveChangesAsync(ct);
    }

    private async Task SendFollowPromptAsync(QueueJob job, long leaseVersion, CancellationToken ct)
    {
        var deliveryId = ParseDeliveryId(job.ActionKey, "follow:");
        var delivery = await repository.FindAsync(job.AccountId, deliveryId, ct);
        var revision = delivery is null ? null : await repository.FindRevisionAsync(delivery, ct);
        var account = await GetOperationalAccountAsync(job.AccountId, timeProvider.GetUtcNow(), ct);
        if (delivery?.Contact is null || revision is null || account is null || delivery.Status != DeliveryStatus.AwaitingFollow)
        { job.Fail(leaseVersion); await repository.SaveChangesAsync(ct); return; }
        if (!MessagingWindowPolicy.EvaluateAfterInteraction(delivery.CommentCreatedAtUtc, delivery.Contact.LastInteractionAtUtc, timeProvider.GetUtcNow()).IsEligible)
        { delivery.Close(); job.Complete(leaseVersion); await repository.SaveChangesAsync(ct); return; }
        await DispatchMessageAsync(account, job, leaseVersion, delivery.Contact.Igsid, revision.FollowPrompt, ct);
    }

    private async Task ProcessInteractionAsync(QueueJob job, long leaseVersion, CancellationToken ct)
    {
        var interaction = job.InboundEventId is null ? null : await repository.FindInteractionAsync(job.AccountId, job.InboundEventId.Value, ct);
        if (interaction?.OccurredAtUtc is null || string.IsNullOrWhiteSpace(interaction.SenderIdsId))
        { job.Complete(leaseVersion); await repository.SaveChangesAsync(ct); return; }

        var normalizedText = KeywordNormalizer.Normalize(interaction.Text ?? string.Empty);
        var materialRequested = normalizedText == "quero"
            || metaOptions.QuickRepliesValidated && interaction.ReplyPayload == "CHATCRAFT_MATERIAL_REQUEST";
        var followConfirmed = normalizedText is "ja segui" or "ja segui sim"
            || metaOptions.QuickRepliesValidated && interaction.ReplyPayload == "CHATCRAFT_FOLLOW_CONFIRMED";
        var candidates = await repository.FindCandidatesAsync(job.AccountId, interaction.SenderIdsId, ct);
        if (candidates.Count != 1 || !candidates[0].CanAcceptInteraction(interaction.OccurredAtUtc.Value)
            || !MessagingWindowPolicy.EvaluateAfterInteraction(candidates[0].CommentCreatedAtUtc, interaction.OccurredAtUtc.Value, timeProvider.GetUtcNow()).IsEligible)
        { job.Complete(leaseVersion); await repository.SaveChangesAsync(ct); return; }
        if (candidates[0].Status == DeliveryStatus.AwaitingInteraction && !materialRequested
            || candidates[0].Status == DeliveryStatus.AwaitingFollow && !followConfirmed)
        { job.Complete(leaseVersion); await repository.SaveChangesAsync(ct); return; }

        await using var transaction = await repository.BeginTransactionAsync(ct);
        var delivery = await repository.LockAsync(job.AccountId, candidates[0].Id, ct);
        if (delivery is null || !delivery.CanAcceptInteraction(interaction.OccurredAtUtc.Value)
            || delivery.Status == DeliveryStatus.AwaitingInteraction && !materialRequested
            || delivery.Status == DeliveryStatus.AwaitingFollow && !followConfirmed)
        { job.Complete(leaseVersion); await repository.SaveChangesAsync(ct); await transaction.CommitAsync(ct); return; }
        var revision = await repository.FindRevisionAsync(delivery, ct)
            ?? throw new InvalidOperationException("Revisão da entrega ausente.");
        var occurredAt = interaction.OccurredAtUtc.Value.ToUniversalTime();
        var now = timeProvider.GetUtcNow();
        var contact = await repository.FindContactAsync(job.AccountId, interaction.SenderIdsId, ct);
        if (contact is null) { contact = new Contact(job.AccountId, interaction.SenderIdsId, occurredAt); repository.AddContact(contact); }
        else contact.MarkInteraction(occurredAt);

        var firstRequest = delivery.Status == DeliveryStatus.AwaitingInteraction;
        if (firstRequest) delivery.RecordInteraction(contact.Id, occurredAt, revision.RequiresFollow);

        if (firstRequest && !revision.RequiresFollow)
            EnqueueMaterial();
        else if (firstRequest || metaOptions.FollowerLookupValidated && delivery.TryStartFollowerRecheck())
        {
            var followerStatus = await LookupFollowerStatusAsync(job.AccountId, interaction.SenderIdsId, ct);
            if (followerStatus == MetaFollowerStatus.Following)
            {
                delivery.ConfirmFollow();
                EnqueueMaterial();
            }
            else if (followerStatus == MetaFollowerStatus.NotFollowing && (firstRequest || delivery.FollowerRecheckCount < 3))
            {
                var key = firstRequest ? $"follow:{delivery.Id:N}" : $"follow:{delivery.Id:N}:{interaction.Id:N}";
                repository.Enqueue(new QueueJob(job.AccountId, key, EJobType.Interaction, EJobStatus.Queued,
                    now, DateTimeOffset.MinValue, 0, 0, interaction.Id));
            }
        }

        void EnqueueMaterial() => repository.Enqueue(new QueueJob(job.AccountId, $"material:{delivery.Id:N}",
            EJobType.Material, EJobStatus.Queued, now, DateTimeOffset.MinValue, 0, 0, interaction.Id));

        job.Complete(leaseVersion);
        await repository.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
    }

    private async Task<MetaFollowerStatus> LookupFollowerStatusAsync(Guid accountId, string igsid, CancellationToken ct)
    {
        if (!metaOptions.FollowerLookupValidated) return MetaFollowerStatus.Unavailable;
        var connected = await GetOperationalAccountAsync(accountId, timeProvider.GetUtcNow(), ct);
        if (connected is null) return MetaFollowerStatus.Unavailable;
        try { return await CallMetaAsync(connected, () => meta.GetFollowerStatusAsync(igsid, connected.AccessToken, ct), ct); }
        catch (MetaApiException) { return MetaFollowerStatus.Unavailable; }
        catch (HttpRequestException) { return MetaFollowerStatus.Unavailable; }
    }

    private async Task SendMaterialAsync(QueueJob job, long leaseVersion, CancellationToken ct)
    {
        var deliveryId = ParseDeliveryId(job.ActionKey, "material:");
        var delivery = await repository.FindAsync(job.AccountId, deliveryId, ct);
        var revision = delivery is null ? null : await repository.FindRevisionAsync(delivery, ct);
        var account = await GetOperationalAccountAsync(job.AccountId, timeProvider.GetUtcNow(), ct);
        if (delivery?.Contact is null || revision is null || account is null || delivery.Status != DeliveryStatus.Ready)
        { job.Fail(leaseVersion); await repository.SaveChangesAsync(ct); return; }
        if (!MessagingWindowPolicy.EvaluateAfterInteraction(delivery.CommentCreatedAtUtc, delivery.Contact.LastInteractionAtUtc, timeProvider.GetUtcNow()).IsEligible)
        { delivery.Close(); job.Complete(leaseVersion); await repository.SaveChangesAsync(ct); return; }
        var trackedLink = await repository.FindLinkAsync(delivery.Id, ct);
        string publicUrl;
        if (trackedLink is null)
        {
            if (!Uri.TryCreate(options.Value.PublicBaseUrl, UriKind.Absolute, out var publicBase) || publicBase.Scheme != Uri.UriSchemeHttps)
            { job.Fail(leaseVersion); await repository.SaveChangesAsync(ct); return; }
            var linkToken = tracking.Create();
            trackedLink = new TrackedLink(delivery.Id, linkToken.Hash, linkToken.EncryptedToken, revision.DestinationUrl, timeProvider.GetUtcNow().AddDays(30));
            repository.AddLink(trackedLink);
            await repository.SaveChangesAsync(ct);
            publicUrl = new Uri(publicBase.ToString().TrimEnd('/') + "/r/" + linkToken.Token).ToString();
        }
        else
        {
            var token = tracking.Unprotect(trackedLink.EncryptedToken);
            publicUrl = new Uri(new Uri(options.Value.PublicBaseUrl.TrimEnd('/') + "/"), "r/" + token).ToString();
        }
        var text = revision.DeliveryMessage.Contains("{link}", StringComparison.Ordinal)
            ? revision.DeliveryMessage.Replace("{link}", publicUrl, StringComparison.Ordinal)
            : revision.DeliveryMessage + " " + publicUrl;
        await DispatchMessageAsync(account, job, leaseVersion, delivery.Contact.Igsid, text, ct,
            onAccepted: atUtc =>
            {
                delivery.MarkMaterialSent(atUtc);
                if (revision.ReminderDelayMinutes > 0 && !string.IsNullOrWhiteSpace(revision.ReminderMessage))
                    repository.Enqueue(new QueueJob(job.AccountId, $"reminder:{delivery.Id:N}", EJobType.Reminder,
                        EJobStatus.Queued, atUtc.AddMinutes(revision.ReminderDelayMinutes), DateTimeOffset.MinValue, 0, 0, null));
            });
    }

    private async Task SendReminderAsync(QueueJob job, long leaseVersion, CancellationToken ct)
    {
        var deliveryId = ParseDeliveryId(job.ActionKey, "reminder:");
        await using var transaction = await repository.BeginTransactionAsync(ct);
        var delivery = await repository.LockAsync(job.AccountId, deliveryId, ct);
        if (delivery is null || delivery.Status != DeliveryStatus.Sent || delivery.FirstOpenedAtUtc is not null || !delivery.TryBeginReminder(timeProvider.GetUtcNow()))
        { job.Complete(leaseVersion); await repository.SaveChangesAsync(ct); await transaction.CommitAsync(ct); return; }
        var contact = delivery.ContactId is null ? null : await repository.FindContactAsync(job.AccountId, delivery.ContactId.Value, ct);
        var revision = await repository.FindRevisionAsync(delivery, ct)
            ?? throw new InvalidOperationException("Revisão da entrega ausente.");
        var now = timeProvider.GetUtcNow();
        if (contact is null || !MessagingWindowPolicy.EvaluateAfterInteraction(delivery.CommentCreatedAtUtc, contact.LastInteractionAtUtc, now).IsEligible)
        { job.Complete(leaseVersion); await repository.SaveChangesAsync(ct); await transaction.CommitAsync(ct); return; }
        var account = await GetOperationalAccountAsync(job.AccountId, now, ct);
        if (account is null) { job.Fail(leaseVersion); await repository.SaveChangesAsync(ct); await transaction.CommitAsync(ct); return; }
        if (!job.MarkDispatchStarted(leaseVersion, now)) return;
        var attempt = BeginAttempt(job, now);
        await repository.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        var messageId = await CallMetaAsync(account,
            () => meta.SendTextMessageAsync(account.Account.MetaAccountId, contact.Igsid, revision.ReminderMessage, account.AccessToken, ct), ct);
        if (string.IsNullOrWhiteSpace(messageId)) { job.MarkUncertain(leaseVersion); attempt.Complete(EAttemptOutcome.Uncertain, timeProvider.GetUtcNow()); }
        else { job.Complete(leaseVersion); attempt.ProviderMessageId = messageId; attempt.Complete(EAttemptOutcome.Success, timeProvider.GetUtcNow()); }
        await repository.SaveChangesAsync(ct);
    }

    private async Task DispatchMessageAsync(ConnectedAccount account, QueueJob job, long leaseVersion,
        string recipient, string text, CancellationToken ct, Action<DateTimeOffset>? onAccepted = null)
    {
        var now = timeProvider.GetUtcNow();
        if (!job.MarkDispatchStarted(leaseVersion, now)) return;
        var attempt = BeginAttempt(job, now);
        await repository.SaveChangesAsync(ct);
        var messageId = await CallMetaAsync(account,
            () => meta.SendTextMessageAsync(account.Account.MetaAccountId, recipient, text, account.AccessToken, ct), ct);
        if (string.IsNullOrWhiteSpace(messageId)) { job.MarkUncertain(leaseVersion); attempt.Complete(EAttemptOutcome.Uncertain, timeProvider.GetUtcNow()); }
        else { onAccepted?.Invoke(timeProvider.GetUtcNow()); job.Complete(leaseVersion); attempt.ProviderMessageId = messageId; attempt.Complete(EAttemptOutcome.Success, timeProvider.GetUtcNow()); }
        await repository.SaveChangesAsync(ct);
    }

    private async Task<ConnectedAccount?> GetOperationalAccountAsync(Guid accountId, DateTimeOffset now, CancellationToken ct)
    {
        var account = await repository.FindAccountAsync(accountId, ct);
        var credential = account?.Credentials.SingleOrDefault(x => x.Id == account.ActiveCredentialId);
        if (account?.Status != EConnectionStatus.Operational || credential is null) return null;
        if (!credential.IsUsableAt(now))
        {
            credential.Revoke(); account.RequireReconnect(); await repository.SaveChangesAsync(ct); return null;
        }
        try { return new ConnectedAccount(account, credential, protector.Unprotect(credential.Ciphertext), account.Version); }
        catch (CryptographicException)
        {
            credential.Revoke(); account.RequireReconnect(); await repository.SaveChangesAsync(ct); return null;
        }
    }

    private async Task<T> CallMetaAsync<T>(ConnectedAccount account, Func<Task<T>> operation, CancellationToken ct)
    {
        try { return await operation(); }
        catch (MetaApiException error) when (error.GraphErrorCode == 190 || error.StatusCode == 401)
        {
            if (account.Account.Version == account.VersionAtRequest
                && account.Account.ActiveCredentialId == account.Credential.Id
                && account.Account.Status == EConnectionStatus.Operational)
            {
                account.Credential.Revoke();
                account.Account.RequireReconnect();
                if (!await repository.TrySaveCredentialRevocationAsync(ct))
                {
                    CredentialChanged(logger);
                }
            }
            throw;
        }
    }

    private JobAttempt BeginAttempt(QueueJob job, DateTimeOffset now)
    {
        var attempt = new JobAttempt(job.AttemptCount, now, null, null, null, job.Id);
        repository.AddAttempt(attempt);
        return attempt;
    }

    private static TimeSpan RetryDelay(MetaApiException? error, int attempt) => error?.RetryAfter is { } retryAfter
        ? TimeSpan.FromSeconds(Math.Clamp(retryAfter.TotalSeconds, 1, 3600))
        : TimeSpan.FromSeconds(Math.Min(300, 5 * Math.Pow(2, Math.Max(0, attempt - 1))));

    private sealed record ConnectedAccount(InstagramAccount Account, InstagramCredential Credential, string AccessToken, long VersionAtRequest);

    [LoggerMessage(1, LogLevel.Warning, "A Meta retornou HTTP {StatusCode} no job {JobId}, tentativa {Attempt}.")]
    private static partial void MetaFailed(ILogger logger, int statusCode, Guid jobId, int attempt);

    [LoggerMessage(2, LogLevel.Warning, "Falha de transporte {ErrorType} no job {JobId}, tentativa {Attempt}, dispatch_started={DispatchStarted}.")]
    private static partial void TransportFailed(ILogger logger, string errorType, Guid jobId, int attempt, bool dispatchStarted);

    [LoggerMessage(3, LogLevel.Information, "O job {JobId} perdeu a reserva. O envio foi interrompido.")]
    private static partial void LeaseLost(ILogger logger, Guid jobId);

    [LoggerMessage(4, LogLevel.Error, "Falha ao processar o job {JobId}. Estado do envio {SendState}.")]
    private static partial void ProcessingFailed(ILogger logger, Exception error, Guid jobId, string sendState);

    [LoggerMessage(5, LogLevel.Information, "Credencial renovada durante a chamada à Meta. A resposta anterior foi descartada.")]
    private static partial void CredentialChanged(ILogger logger);

    private static Guid ParseDeliveryId(string actionKey, string prefix) =>
        actionKey.StartsWith(prefix, StringComparison.Ordinal) && Guid.TryParseExact(actionKey[prefix.Length..].Split(':', 2)[0], "N", out var id)
            ? id : throw new InvalidOperationException("Ação de fila inválida.");

}
