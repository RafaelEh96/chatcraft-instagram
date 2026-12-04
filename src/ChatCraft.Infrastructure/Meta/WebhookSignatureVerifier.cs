using System.Security.Cryptography;
using System.Text;

namespace ChatCraft.Infrastructure.Meta;

public static class WebhookSignatureVerifier
{
    public static bool Verify(ReadOnlySpan<byte> rawBody, string? signatureHeader, string appSecret)
    {
        if (rawBody.IsEmpty || string.IsNullOrWhiteSpace(appSecret) || signatureHeader is null || !signatureHeader.StartsWith("sha256=", StringComparison.OrdinalIgnoreCase)) return false;
        byte[] supplied;
        try { supplied = Convert.FromHexString(signatureHeader[7..]); }
        catch (FormatException) { return false; }
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(appSecret));
        var expected = hmac.ComputeHash(rawBody.ToArray());
        return supplied.Length == expected.Length && CryptographicOperations.FixedTimeEquals(supplied, expected);
    }
}
