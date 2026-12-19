using System.ComponentModel.DataAnnotations;
using ChatCraft.Domain.Enums;
using ChatCraft.Domain.Models.Automation;
using ChatCraft.Infrastructure.Meta;
using ChatCraft.Repository.Panel;

namespace ChatCraft.Service.Panel;

public sealed class AutomationService(IAutomationRepository repository, IInstagramMediaClient mediaClient,
    ICredentialProtector protector, MetaApiOptions metaOptions, TimeProvider clock)
{
    public Task<List<AccountSummary>> GetAccountsAsync(CancellationToken ct) =>
        repository.ListAccountsAsync(clock.GetUtcNow(), ct);

    public Task<List<AutomationRule>> GetRulesAsync(CancellationToken ct) =>
        repository.ListRulesAsync(ct);

    public async Task<MediaCatalogResult> GetMediaAsync(Guid accountId, Func<Task> requireOperator, CancellationToken ct)
    {
        if (accountId == Guid.Empty) throw new AutomationException("Selecione uma conta válida.");
        var account = await repository.FindAccountAsync(accountId, ct)
            ?? throw new AutomationException("A conta selecionada não está disponível.");
        var credential = account.Credentials.SingleOrDefault(x => x.Id == account.ActiveCredentialId);
        if (account.Status != EConnectionStatus.Operational || credential is null || !credential.IsUsableAt(clock.GetUtcNow()))
            return new MediaCatalogResult([], false, false, true, "Esta conta precisa ser conectada ou reconectada para consultar as mídias.");
        await requireOperator();
        return await mediaClient.GetAsync(account.MetaAccountId, protector.Unprotect(credential.Ciphertext), ct);
    }

    public async Task<Guid> SaveAsync(SaveAutomation model, Func<Task> requireOperator, CancellationToken ct)
    {
        Validate(model);
        var mediaIds = model.AnyMedia ? [] : ParseMediaIds(model.MediaIds);
        if (!model.AnyMedia && mediaIds.Length == 0)
            throw new AutomationException("Selecione ao menos uma publicação ou marque “Qualquer publicação”.");

        if (!await repository.AccountExistsAsync(model.AccountId, ct))
            throw new AutomationException("A conta selecionada não está disponível.");

        AutomationRule? existing = null;
        if (model.RuleId is Guid ruleId)
        {
            existing = await FindRuleAsync(model.AccountId, ruleId, ct);
            if (model.ExpectedRevision != existing.CurrentRevision)
                throw new AutomationException("Esta regra mudou em outra sessão. Recarregue os dados antes de salvar.");
        }

        if (!metaOptions.FollowerLookupValidated && model.RequiresFollow != (existing?.Current.RequiresFollow ?? false))
            throw new AutomationException(model.RequiresFollow
                ? "A exigência de seguir só pode ser ativada depois que a consulta da Meta for validada."
                : "A exigência de seguir desta regra fica preservada até a validação da consulta da Meta.");

        var newIds = mediaIds.Except(existing?.Current.MediaIds ?? [], StringComparer.Ordinal).ToArray();
        if (newIds.Length > 0)
        {
            var catalog = await GetMediaAsync(model.AccountId, requireOperator, ct);
            if (!catalog.IsAvailable)
                throw new AutomationException(catalog.Error ?? "Não foi possível validar as publicações da conta.");
            if (newIds.Except(catalog.Items.Select(x => x.Id), StringComparer.Ordinal).Any())
                throw new AutomationException("Uma publicação selecionada não pertence ao catálogo recente desta conta. Atualize a lista e tente novamente.");
        }

        var now = clock.GetUtcNow();
        var id = existing?.Id ?? Guid.CreateVersion7();
        var revision = BuildRevision(id, model.AccountId, (existing?.CurrentRevision ?? 0) + 1, model, mediaIds, now);
        if (existing is null)
            repository.Add(new AutomationRule(id, model.AccountId, model.Name, true, now, revision));
        else
        {
            existing.Rename(model.Name);
            existing.Edit(revision);
        }

        await requireOperator();
        await SaveChangesAsync(ct);
        return id;
    }

    public async Task SetPausedAsync(Guid accountId, Guid ruleId, bool paused, CancellationToken ct)
    {
        if (accountId == Guid.Empty || ruleId == Guid.Empty) throw new AutomationException("Conta ou regra inválida.");
        var rule = await FindRuleAsync(accountId, ruleId, ct);
        if (paused) rule.Pause(); else rule.Resume();
        await SaveChangesAsync(ct);
    }

    private async Task<AutomationRule> FindRuleAsync(Guid accountId, Guid ruleId, CancellationToken ct) =>
        await repository.FindRuleAsync(accountId, ruleId, ct)
            ?? throw new AutomationException("A regra não pertence à conta selecionada.");

    private async Task SaveChangesAsync(CancellationToken ct)
    {
        if (!await repository.TrySaveAsync(ct))
            throw new AutomationException("Não foi possível salvar a revisão. Recarregue a regra e tente novamente.");
    }

    private static AutomationRevision BuildRevision(Guid ruleId, Guid accountId, int version, SaveAutomation model, IReadOnlyCollection<string> mediaIds, DateTimeOffset now) =>
        new(ruleId, accountId, version, Split(model.Keywords), mediaIds, now,
            model.InitialMessage.Trim(), model.InitialButtonText.Trim(), model.RequiresFollow, model.FollowPrompt.Trim(),
            model.DeliveryMessage.Trim(), new Uri(model.DestinationUrl, UriKind.Absolute).AbsoluteUri,
            model.ReminderMessage.Trim(), model.ReminderDelayMinutes);

    private static string[] Split(string? text) => (text ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Where(x => x.Length <= 200).Distinct(StringComparer.Ordinal).Take(100).ToArray();

    private static string[] ParseMediaIds(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var values = text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (values.Length > 100 || values.Any(x => !System.Text.RegularExpressions.Regex.IsMatch(x, "^[0-9]{1,64}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant)))
            throw new AutomationException("Uma ou mais publicações selecionadas têm um identificador inválido.");
        return values.Distinct(StringComparer.Ordinal).ToArray();
    }

    private static void Validate(SaveAutomation model)
    {
        if (model.AccountId == Guid.Empty) throw new AutomationException("Selecione uma conta.");
        var errors = new List<ValidationResult>();
        if (!Validator.TryValidateObject(model, new ValidationContext(model), errors, validateAllProperties: true))
            throw new AutomationException(string.Join(" ", errors.Select(x => x.ErrorMessage).Where(x => !string.IsNullOrWhiteSpace(x))));
        if (!Uri.TryCreate(model.DestinationUrl, UriKind.Absolute, out var destination) || destination.Scheme != Uri.UriSchemeHttps)
            throw new AutomationException("O destino precisa ser uma URL HTTPS válida.");
        if (model.RequiresFollow && string.IsNullOrWhiteSpace(model.FollowPrompt))
            throw new AutomationException("Informe o texto para confirmar que a pessoa segue o perfil.");
        if (!string.IsNullOrWhiteSpace(model.ReminderMessage)
            && model.ReminderDelayMinutes is < SaveAutomation.ReminderDelayMinimumMinutes or > SaveAutomation.ReminderDelayMaximumMinutes)
            throw new AutomationException("Com o lembrete ativado, escolha um atraso entre 1 e 1439 minutos.");
    }
}
