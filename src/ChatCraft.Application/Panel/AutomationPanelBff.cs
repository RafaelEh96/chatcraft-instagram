using ChatCraft.Domain.Enums;
using ChatCraft.Service.Panel;
using Microsoft.Extensions.DependencyInjection;

namespace ChatCraft.Application.Panel;

public sealed class AutomationPanelBff(IOperatorSession session, IServiceScopeFactory scopes, PanelFeatures features)
{
    public bool FollowerLookupValidated => features.FollowerLookupValidated;

    public Task<IReadOnlyList<PanelAccount>> GetAccountsAsync(CancellationToken ct = default) =>
        ExecuteAsync<IReadOnlyList<PanelAccount>>(async service =>
            (await service.GetAccountsAsync(ct)).Select(x => new PanelAccount(x.Id, x.MetaAccountId,
                x.Status == EConnectionStatus.Operational, x.HasUsableCredential)).ToArray());

    public Task<IReadOnlyList<PanelRule>> GetRulesAsync(CancellationToken ct = default) =>
        ExecuteAsync<IReadOnlyList<PanelRule>>(async service =>
            (await service.GetRulesAsync(ct)).Select(rule =>
            {
                var r = rule.Current;
                return new PanelRule(rule.Id, rule.AccountId, rule.Name, rule.IsEnabled, rule.CurrentRevision,
                    new PanelRevision(r.Keywords, r.MediaIds, r.InitialMessage, r.InitialButtonText, r.RequiresFollow,
                        r.FollowPrompt, r.DeliveryMessage, r.DestinationUrl, r.ReminderMessage, r.ReminderDelayMinutes));
            }).ToArray());

    public Task<MediaCatalogResult> GetMediaAsync(Guid accountId, CancellationToken ct = default) =>
        ExecuteAsync(async service =>
        {
            var result = await service.GetMediaAsync(accountId, RequireOperatorAsync, ct);
            var items = result.Items.Select(x => new InstagramMediaItem(x.Id, x.Type, x.Caption, x.ThumbnailUrl,
                x.Permalink, x.CreatedAtUtc)).ToArray();
            return new MediaCatalogResult(items, result.HasMore, result.IsAvailable, result.NeedsReconnect, result.Error);
        });

    public Task<Guid> SaveAsync(AutomationEditModel model, CancellationToken ct = default)
    {
        var command = new SaveAutomation(model.RuleId, model.ExpectedRevision, model.AccountId, model.AnyMedia,
            model.Name, model.Keywords, model.MediaIds, model.InitialMessage, model.InitialButtonText,
            model.RequiresFollow, model.FollowPrompt, model.DeliveryMessage, model.DestinationUrl,
            model.ReminderMessage, model.ReminderDelayMinutes);
        return ExecuteAsync(service => service.SaveAsync(command, RequireOperatorAsync, ct));
    }

    public Task SetPausedAsync(Guid accountId, Guid ruleId, bool paused, CancellationToken ct = default) =>
        ExecuteAsync(async service =>
        {
            await service.SetPausedAsync(accountId, ruleId, paused, ct);
            return true;
        });

    private async Task RequireOperatorAsync()
    {
        if (!await session.IsActiveAsync())
            throw new UnauthorizedAccessException("Sua sessão expirou. Entre novamente.");
    }

    // O circuito Blazor pode durar horas e executar operações simultâneas.
    // Cada chamada recebe um escopo próprio, depois de validar a sessão do circuito.
    private async Task<T> ExecuteAsync<T>(Func<AutomationService, Task<T>> operation)
    {
        await RequireOperatorAsync();
        await using var scope = scopes.CreateAsyncScope();
        try
        {
            return await operation(scope.ServiceProvider.GetRequiredService<AutomationService>());
        }
        catch (AutomationException ex)
        {
            throw new PanelOperationException(ex.Message);
        }
    }
}
