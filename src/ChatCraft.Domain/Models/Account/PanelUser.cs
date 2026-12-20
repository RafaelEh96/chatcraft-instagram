namespace ChatCraft.Domain.Models.Account;

public sealed class PanelUser
{
    public Guid Id { get; private set; }
    public string Username { get; private set; }
    public string NormalizedUsername { get; private set; }
    public string PasswordHash { get; private set; } = string.Empty;

    public PanelUser(string username, string normalizedUsername)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedUsername);
        Id = Guid.CreateVersion7();
        Username = username;
        NormalizedUsername = normalizedUsername;
    }

    public void SetPasswordHash(string hash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hash);
        PasswordHash = hash;
    }
}
