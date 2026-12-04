using System.Text;
using Microsoft.AspNetCore.DataProtection;

namespace ChatCraft.Infrastructure.Meta;

public sealed class DataProtectionCredentialProtector(IDataProtectionProvider provider) : ICredentialProtector
{
    private readonly IDataProtector _protector = provider.CreateProtector("ChatCraft.MetaCredential.v1");
    public byte[] Protect(string token) => _protector.Protect(Encoding.UTF8.GetBytes(token));
    public string Unprotect(byte[] ciphertext) => Encoding.UTF8.GetString(_protector.Unprotect(ciphertext));
}
