using System.Security.Cryptography;
using System.Text;
using Janus.Api.Configuration;

namespace Janus.Api.Security;

/// <summary>
/// Chiffre les secrets du second facteur avant leur écriture en base (AES-256-GCM, nonce aléatoire) : une copie de la base ne
/// suffit pas à fabriquer un code. L'identifiant du compte est authentifié avec le secret : un secret déplacé sur un autre
/// compte ne se déchiffre pas. Format : <c>v1.</c> puis base64(nonce, étiquette, texte chiffré).
/// </summary>
public sealed class SecondFactorProtector(AccountsSettings settings)
{
    private const string Version = "v1.";
    private const int NonceBytes = 12;
    private const int TagBytes = 16;

    /// <summary>Chiffre un secret pour un compte.</summary>
    public string Protect(byte[] secret, string login)
    {
        ArgumentNullException.ThrowIfNull(secret);
        var output = new byte[NonceBytes + TagBytes + secret.Length];
        RandomNumberGenerator.Fill(output.AsSpan(0, NonceBytes));
        using var aes = new AesGcm(settings.SecretKey, TagBytes);
        aes.Encrypt(output.AsSpan(0, NonceBytes), secret, output.AsSpan(NonceBytes + TagBytes), output.AsSpan(NonceBytes, TagBytes), Encoding.UTF8.GetBytes(login));
        return Version + Convert.ToBase64String(output);
    }

    /// <summary>Déchiffre un secret ; null s'il est illisible (clé changée, valeur modifiée, autre compte).</summary>
    public byte[]? Unprotect(string? stored, string login)
    {
        if (stored is null || !stored.StartsWith(Version, StringComparison.Ordinal))
            return null;
        var buffer = new byte[stored.Length];
        if (!Convert.TryFromBase64String(stored[Version.Length..], buffer, out var length) || length <= NonceBytes + TagBytes)
            return null;
        var secret = new byte[length - NonceBytes - TagBytes];
        using var aes = new AesGcm(settings.SecretKey, TagBytes);
        try
        {
            aes.Decrypt(buffer.AsSpan(0, NonceBytes), buffer.AsSpan(NonceBytes + TagBytes, secret.Length), buffer.AsSpan(NonceBytes, TagBytes), secret, Encoding.UTF8.GetBytes(login));
            return secret;
        }
        catch (AuthenticationTagMismatchException)
        {
            return null;
        }
    }
}
