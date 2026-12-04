namespace ChatCraft.Domain.Models.Automation;

public sealed class AutomationRule
{
    private readonly List<AutomationRevision> _revisions = [];
    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public int CurrentRevision { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public bool IsEnabled { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public IReadOnlyCollection<AutomationRevision> Revisions => _revisions.AsReadOnly();

    private AutomationRule() { }

    public AutomationRule(Guid id, Guid accountId, string name, bool isEnabled, DateTimeOffset createdAtUtc, AutomationRevision firstRevision)
    {
        if (id == Guid.Empty || accountId == Guid.Empty || string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Regra inválida.");
        if (firstRevision.RuleId != id || firstRevision.AccountId != accountId || firstRevision.Revision != 1) throw new ArgumentException("A primeira revisão deve pertencer à regra, à conta e ter versão 1.");
        Id = id; AccountId = accountId; Name = name.Trim(); IsEnabled = isEnabled;
        CreatedAtUtc = createdAtUtc.ToUniversalTime(); CurrentRevision = 1; _revisions.Add(firstRevision);
    }

    public AutomationRevision Current => Revisions.Single(x => x.Revision == CurrentRevision);

    public void Edit(AutomationRevision revision)
    {
        if (revision.RuleId != Id || revision.AccountId != AccountId || revision.Revision != CurrentRevision + 1) throw new ArgumentException("A revisão deve pertencer à regra e conta e avançar exatamente uma versão.");
        _revisions.Add(revision);
        CurrentRevision = revision.Revision;
    }

    public void Pause() => IsEnabled = false;
    public void Resume() => IsEnabled = true;
    public void Rename(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("O nome da regra é obrigatório.", nameof(name));
        Name = name.Trim();
    }
}
