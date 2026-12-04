using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.AspNetCore.DataProtection;

namespace ChatCraft.Infrastructure.Meta;

public sealed class TrackingTokenService(IDataProtectionProvider provider)
{
    private readonly IDataProtector _protector = provider.CreateProtector("ChatCraft.TrackedLinkToken.v1");
    public (string Token, string Hash, byte[] EncryptedToken) Create()
    {
        var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var bytes = Encoding.UTF8.GetBytes(token);
        return (token, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), _protector.Protect(bytes));
    }
    public string Unprotect(byte[] encryptedToken) => Encoding.UTF8.GetString(_protector.Unprotect(encryptedToken));
    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
}
