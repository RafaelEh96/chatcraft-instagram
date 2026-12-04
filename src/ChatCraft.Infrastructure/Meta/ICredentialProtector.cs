namespace ChatCraft.Infrastructure.Meta;

public interface ICredentialProtector
{
    byte[] Protect(string token);
    string Unprotect(byte[] ciphertext);
}
