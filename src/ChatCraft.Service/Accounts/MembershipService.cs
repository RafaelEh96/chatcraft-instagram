using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ChatCraft.Domain.Models.Account;
using ChatCraft.Repository.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;

namespace ChatCraft.Service.Accounts;

public sealed record PanelIdentity(Guid UserId, string Username, Membership Company, bool IsOperator = false);
public sealed class MembershipException(string message) : Exception(message);

public sealed class MembershipService(IMembershipRepository repository, IPasswordHasher<PanelUser> passwords,
    IConfiguration configuration, TimeProvider clock)
{
    private const string Reserved = ":operator";
    private string? Operator => configuration["Operator:Username"];

    public async Task<PanelIdentity> RegisterAsync(string username, string password, string company, string code, CancellationToken ct)
    {
        username = username.Trim();
        if (!ValidUsername(username) || string.Equals(username, Operator, StringComparison.OrdinalIgnoreCase))
            throw new MembershipException("Escolha outro usuário com 3 a 48 letras, números, pontos, traços ou sublinhados.");
        if (password.Length is < 15 or > 128 || string.IsNullOrWhiteSpace(password))
            throw new MembershipException("Use uma senha de 15 a 128 caracteres. Uma frase longa também funciona.");

        var user = new PanelUser(username, username.ToUpperInvariant());
        user.SetPasswordHash(passwords.HashPassword(user, password));
        var membership = await AddCompanyAsync(user.Id, company, code, user, ct);
        return new(user.Id, user.Username, membership);
    }

    public async Task<PanelIdentity?> LoginAsync(string username, string password, CancellationToken ct)
    {
        username = username.Trim();
        if (string.IsNullOrEmpty(password) || password.Length > 1024) return null;
        var legacy = !string.IsNullOrWhiteSpace(Operator) && string.Equals(username, Operator, StringComparison.Ordinal);
        if (legacy)
        {
            var expected = configuration["Operator:Password"];
            if (string.IsNullOrEmpty(expected) || !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(password), Encoding.UTF8.GetBytes(expected))) return null;
        }
        else if (!ValidUsername(username)) return null;

        var user = await repository.FindAsync(legacy ? Reserved : username.ToUpperInvariant(), ct);
        if (legacy && user is null)
        {
            var initial = new PanelUser(username, Reserved);
            initial.SetPasswordHash("external");
            var admin = new CompanyMember(Company.LegacyId, initial.Id, true);
            user = await repository.AddAsync(initial, null, admin, null, ct)
                ? initial : await repository.FindAsync(Reserved, ct);
        }
        if (user is null || (!legacy && passwords.VerifyHashedPassword(user, user.PasswordHash, password)
                == PasswordVerificationResult.Failed)) return null;
        var companies = await repository.ListAsync(user.Id, ct);
        return new(user.Id, user.Username, companies.FirstOrDefault() ?? new Membership(Guid.Empty, "", false), legacy);
    }

    public Task<List<Membership>> ListAsync(Guid userId, CancellationToken ct) => repository.ListAsync(userId, ct);
    public Task<List<TeamMember>> TeamAsync(Guid companyId, CancellationToken ct) => repository.TeamAsync(companyId, ct);

    public async Task<Membership> AddCompanyAsync(Guid userId, string name, string code, PanelUser? newUser, CancellationToken ct)
    {
        name = name.Trim();
        code = code.Trim();
        if ((code.Length > 0) == (name.Length > 0))
            throw new MembershipException("Informe o nome de uma nova empresa ou um código de convite.");
        CompanyInvite? invite = null;
        Company? company = null;
        if (code.Length > 0)
        {
            invite = await repository.FindInviteAsync(Hash(code), clock.GetUtcNow(), ct)
                ?? throw new MembershipException("Convite inválido, vencido ou já utilizado. Peça um novo código.");
        }
        else
        {
            if (name.Length is < 2 or > 100 || name.Any(char.IsControl))
                throw new MembershipException("Informe um nome de empresa com 2 a 100 caracteres.");
            company = new Company(Guid.CreateVersion7(), name);
        }
        var member = new CompanyMember(company?.Id ?? invite!.CompanyId, userId, company != null);
        if (!await repository.AddAsync(newUser, company, member, invite, ct))
            throw new MembershipException("Não foi possível cadastrar. Confira se o usuário já existe ou se o convite ainda é válido.");
        return (await repository.ListAsync(userId, ct)).Single(x => x.Id == member.CompanyId);
    }

    public async Task<string> InviteAsync(Membership company, CancellationToken ct)
    {
        RequireAdmin(company);
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        await repository.IssueAsync(new CompanyInvite(company.Id, Hash(code), clock.GetUtcNow().AddHours(24)), ct);
        return code;
    }

    public async Task RemoveAsync(Membership company, Guid memberId, CancellationToken ct)
    {
        RequireAdmin(company);
        if (!await repository.RemoveAsync(company.Id, memberId, ct))
            throw new MembershipException("Não foi possível remover este membro.");
    }

    private static void RequireAdmin(Membership company)
    {
        if (!company.IsAdmin) throw new MembershipException("Apenas administradores podem gerenciar a equipe.");
    }

    private static string Hash(string code) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code.ToUpperInvariant())));
    private static bool ValidUsername(string name) => Regex.IsMatch(name, @"\A[a-zA-Z0-9_.-]{3,48}\z");
}
