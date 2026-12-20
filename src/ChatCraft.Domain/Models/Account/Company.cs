namespace ChatCraft.Domain.Models.Account;

public sealed class Company
{
    public static readonly Guid LegacyId = new("00000000-0000-0000-0000-000000000001");
    public Guid Id { get; private set; }
    public string Name { get; private set; }

    public Company(Guid id, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Id = id;
        Name = name;
    }
}
