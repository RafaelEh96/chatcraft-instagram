using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ChatCraft.Domain.Enums;
using ChatCraft.Domain.Models.Account;
using ChatCraft.Domain.Models.Automation;
using ChatCraft.Infrastructure.Context;
using ChatCraft.Infrastructure.Meta;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ChatCraft.Web.Panel;

public sealed class AutomationPanelBff : IDisposable
{
    private readonly AuthenticationStateProvider authentication;
    private readonly IServiceScopeFactory scopes;
    private readonly MetaApiOptions metaOptions;
    private readonly OperatorSessionRegistry sessions;
    private readonly InstagramMediaCatalog mediaCatalog;

    public AutomationPanelBff(AuthenticationStateProvider authentication, IServiceScopeFactory scopes, MetaApiOptions metaOptions,
        OperatorSessionRegistry sessions, InstagramMediaCatalog mediaCatalog)
    {
        this.authentication = authentication;
        this.scopes = scopes;
        this.metaOptions = metaOptions;
        this.sessions = sessions;
        this.mediaCatalog = mediaCatalog;
        authentication.AuthenticationStateChanged += OnAuthenticationStateChanged;
    }

    public async Task<IReadOnlyList<PanelAccount>> GetAccountsAsync(CancellationToken cancellationToken = default)
    {
        await RequireOperatorAsync();
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatCraftContext>();
        var now = DateTimeOffset.UtcNow;
        return await db.InstagramAccounts.AsNoTracking().OrderBy(x => x.MetaAccountId)
            .Select(x => new PanelAccount(x.Id, x.MetaAccountId, x.Status,
                x.Credentials.Any(c => c.Id == x.ActiveCredentialId && c.Status == ECredentialStatus.Active && (c.ExpiresAtUtc == null || c.ExpiresAtUtc > now))))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PanelRule>> GetRulesAsync(CancellationToken cancellationToken = default)
    {
        await RequireOperatorAsync();
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatCraftContext>();
        var rules = await db.AutomationRules.AsNoTracking().Include(x => x.Revisions)
            .OrderBy(x => x.CreatedAtUtc).ToListAsync(cancellationToken);
        return rules.Select(x => new PanelRule(x.Id, x.AccountId, x.Name, x.IsEnabled, x.CurrentRevision,
            x.Revisions.Single(r => r.Revision == x.CurrentRevision))).ToArray();
    }

    public async Task<Guid> SaveAsync(AutomationEditModel model, CancellationToken cancellationToken = default)
    {
        await RequireOperatorAsync();
        Validate(model);
        var mediaIds = model.AnyMedia ? [] : ParseMediaIds(model.MediaIds);
        if (!model.AnyMedia && mediaIds.Length == 0)
            throw new PanelOperationException("Selecione ao menos uma publicação ou marque “Qualquer publicação”.");

        string[] previousMediaIds = [];
        await using (var readScope = scopes.CreateAsyncScope())
        {
            var readDb = readScope.ServiceProvider.GetRequiredService<ChatCraftContext>();
            if (!await readDb.InstagramAccounts.AnyAsync(x => x.Id == model.AccountId, cancellationToken))
                throw new PanelOperationException("A conta selecionada não está disponível.");
            if (model.RuleId is not null)
            {
                var existing = await readDb.AutomationRules.AsNoTracking().Include(x => x.Revisions)
                    .SingleOrDefaultAsync(x => x.Id == model.RuleId && x.AccountId == model.AccountId, cancellationToken)
                    ?? throw new PanelOperationException("A regra não pertence à conta selecionada.");
                if (model.ExpectedRevision != existing.CurrentRevision)
                    throw new PanelOperationException("Esta regra mudou em outra sessão. Recarregue os dados antes de salvar.");
                if (model.RequiresFollow && !metaOptions.FollowerLookupValidated && !existing.Current.RequiresFollow)
                    throw new PanelOperationException("A exigência de seguir só pode ser ativada depois que a consulta da Meta for validada.");
                if (!model.RequiresFollow && !metaOptions.FollowerLookupValidated && existing.Current.RequiresFollow)
                    throw new PanelOperationException("A exigência de seguir desta regra fica preservada até a validação da consulta da Meta.");
                previousMediaIds = existing.Current.MediaIds.ToArray();
            }
        }

        if (!model.AnyMedia)
        {
            var oldMedia = previousMediaIds.ToHashSet(StringComparer.Ordinal);
            var needsCatalogValidation = mediaIds.Any(id => !oldMedia.Contains(id));
            if (needsCatalogValidation)
            {
                var catalog = await mediaCatalog.GetAsync(model.AccountId, cancellationToken);
                if (!catalog.IsAvailable)
                    throw new PanelOperationException(catalog.Error ?? "Não foi possível validar as publicações da conta.");
                var available = catalog.Items.Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
                if (mediaIds.Any(id => !oldMedia.Contains(id) && !available.Contains(id)))
                    throw new PanelOperationException("Uma publicação selecionada não pertence ao catálogo recente desta conta. Atualize a lista e tente novamente.");
            }
        }

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatCraftContext>();
        if (!await db.InstagramAccounts.AnyAsync(x => x.Id == model.AccountId, cancellationToken))
            throw new PanelOperationException("A conta selecionada não está disponível.");

        var now = DateTimeOffset.UtcNow;
        var id = model.RuleId ?? Guid.CreateVersion7();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (model.RuleId is null)
        {
            if (model.RequiresFollow && !metaOptions.FollowerLookupValidated)
                throw new PanelOperationException("A exigência de seguir só pode ser ativada depois que a consulta da Meta for validada.");
            var first = BuildRevision(id, model.AccountId, 1, model, mediaIds, now);
            db.AutomationRules.Add(new AutomationRule(id, model.AccountId, model.Name, true, now, first));
        }
        else
        {
            if (model.ExpectedRevision is null or < 1)
                throw new PanelOperationException("Recarregue a regra antes de salvar suas alterações.");
            var rule = await db.AutomationRules.Include(x => x.Revisions)
                .SingleOrDefaultAsync(x => x.Id == id && x.AccountId == model.AccountId, cancellationToken);
            if (rule is null) throw new PanelOperationException("A regra não pertence à conta selecionada.");
            if (rule.CurrentRevision != model.ExpectedRevision.Value)
                throw new PanelOperationException("Esta regra mudou em outra sessão. Recarregue os dados antes de salvar.");
            rule.Rename(model.Name);
            rule.Edit(BuildRevision(id, model.AccountId, model.ExpectedRevision.Value + 1, model, mediaIds, now));
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(cancellationToken);
            throw new PanelOperationException("Não foi possível salvar a revisão. Recarregue a regra e tente novamente.");
        }
        return id;
    }

    public async Task SetPausedAsync(Guid accountId, Guid ruleId, bool paused, CancellationToken cancellationToken = default)
    {
        await RequireOperatorAsync();
        if (accountId == Guid.Empty || ruleId == Guid.Empty) throw new PanelOperationException("Conta ou regra inválida.");
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatCraftContext>();
        var rule = await db.AutomationRules.SingleOrDefaultAsync(x => x.Id == ruleId && x.AccountId == accountId, cancellationToken)
            ?? throw new PanelOperationException("A regra não pertence à conta selecionada.");
        if (paused) rule.Pause(); else rule.Resume();
        await db.SaveChangesAsync(cancellationToken);
    }

    internal async Task RequireOperatorAsync()
    {
        var user = (await authentication.GetAuthenticationStateAsync()).User;
        var sid = user.FindFirstValue("sid");
        if (user.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(sid) || !sessions.IsActive(sid))
            throw new UnauthorizedAccessException("Sua sessão expirou. Entre novamente.");
    }

    private void OnAuthenticationStateChanged(Task<Microsoft.AspNetCore.Components.Authorization.AuthenticationState> stateTask)
        => _ = RefreshAuthenticationStateAsync(stateTask);

    private static async Task RefreshAuthenticationStateAsync(Task<Microsoft.AspNetCore.Components.Authorization.AuthenticationState> stateTask)
    {
        try { _ = await stateTask.ConfigureAwait(false); }
        catch (OperationCanceledException) { }
    }

    public void Dispose() => authentication.AuthenticationStateChanged -= OnAuthenticationStateChanged;

    private static AutomationRevision BuildRevision(Guid ruleId, Guid accountId, int version, AutomationEditModel model, IReadOnlyCollection<string> mediaIds, DateTimeOffset now) =>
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
            throw new PanelOperationException("Uma ou mais publicações selecionadas têm um identificador inválido.");
        return values.Distinct(StringComparer.Ordinal).ToArray();
    }

    private static void Validate(AutomationEditModel model)
    {
        if (model.AccountId == Guid.Empty) throw new PanelOperationException("Selecione uma conta.");
        var errors = new List<ValidationResult>();
        if (!Validator.TryValidateObject(model, new ValidationContext(model), errors, validateAllProperties: true))
            throw new PanelOperationException(string.Join(" ", errors.Select(x => x.ErrorMessage).Where(x => !string.IsNullOrWhiteSpace(x))));
        if (!Uri.TryCreate(model.DestinationUrl, UriKind.Absolute, out var destination) || destination.Scheme != Uri.UriSchemeHttps)
            throw new PanelOperationException("O destino precisa ser uma URL HTTPS válida.");
        if (model.RequiresFollow && string.IsNullOrWhiteSpace(model.FollowPrompt))
            throw new PanelOperationException("Informe o texto para confirmar que a pessoa segue o perfil.");
        if (!string.IsNullOrWhiteSpace(model.ReminderMessage)
            && model.ReminderDelayMinutes is < AutomationEditModel.ReminderDelayMinimumMinutes or > AutomationEditModel.ReminderDelayMaximumMinutes)
            throw new PanelOperationException("Com o lembrete ativado, escolha um atraso entre 1 e 1439 minutos.");
        if (!model.AnyMedia && ParseMediaIds(model.MediaIds).Length == 0)
            throw new PanelOperationException("Selecione ao menos uma publicação ou marque “Qualquer publicação”.");
    }
}

public sealed class AutomationEditModel
{
    public const int ReminderDelayMinimumMinutes = 1;
    public const int ReminderDelayMaximumMinutes = 1439;
    public const int ReminderDelayDefaultMinutes = 60;
    public Guid? RuleId { get; set; }
    public int? ExpectedRevision { get; set; }
    public Guid AccountId { get; set; }
    public bool AnyMedia { get; set; } = true;
    [Required, StringLength(120)] public string Name { get; set; } = "";
    [StringLength(2000)] public string Keywords { get; set; } = "";
    [StringLength(4000)] public string MediaIds { get; set; } = "";
    [Required, StringLength(1000)] public string InitialMessage { get; set; } = "Responda QUERO para receber o material.";
    [StringLength(20)] public string InitialButtonText { get; set; } = "Já respondi";
    public bool RequiresFollow { get; set; }
    [StringLength(1000)] public string FollowPrompt { get; set; } = "Siga o perfil e confirme para continuar.";
    [Required, StringLength(1000)] public string DeliveryMessage { get; set; } = "Aqui está o material: {link}";
    [Required, Url, StringLength(2048)] public string DestinationUrl { get; set; } = "https://example.com/material";
    [StringLength(1000)] public string ReminderMessage { get; set; } = "Conseguiu acessar o material?";
    [Range(0, ReminderDelayMaximumMinutes)] public int ReminderDelayMinutes { get; set; } = ReminderDelayDefaultMinutes;
}

public sealed record PanelAccount(Guid Id, string MetaAccountId, EConnectionStatus Status, bool HasUsableCredential);
public sealed record PanelRule(Guid Id, Guid AccountId, string Name, bool IsEnabled, int CurrentRevision, AutomationRevision Current);
public sealed class PanelOperationException(string message) : Exception(message);
