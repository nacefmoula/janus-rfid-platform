using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Janus.Api.Configuration;

namespace Janus.Api.Features.OnlineSales;

/// <summary>
/// Chiffre les images des dossiers (AES-256-GCM, ADR-019 décision 10). La clé est dérivée de celle des comptes pour ce seul usage ;
/// le numéro du dossier est authentifié avec l'image : une image déplacée sur un autre dossier ne se déchiffre pas.
/// </summary>
public sealed class FileProtector(AccountsSettings settings)
{
    private const int NonceBytes = 12;
    private const int TagBytes = 16;
    private readonly byte[] _key = HKDF.DeriveKey(HashAlgorithmName.SHA256, settings.SecretKey, 32, info: "janus/application-files/v1"u8.ToArray());

    /// <summary>Chiffre une image.</summary>
    public byte[] Protect(byte[] content, long applicationId)
    {
        ArgumentNullException.ThrowIfNull(content);
        var output = new byte[NonceBytes + TagBytes + content.Length];
        RandomNumberGenerator.Fill(output.AsSpan(0, NonceBytes));
        using var aes = new AesGcm(_key, TagBytes);
        aes.Encrypt(output.AsSpan(0, NonceBytes), content, output.AsSpan(NonceBytes + TagBytes), output.AsSpan(NonceBytes, TagBytes), Context(applicationId));
        return output;
    }

    /// <summary>Déchiffre une image ; null si elle est illisible (clé changée, valeur modifiée, autre dossier).</summary>
    public byte[]? Unprotect(byte[]? stored, long applicationId)
    {
        if (stored is null || stored.Length <= NonceBytes + TagBytes)
            return null;
        var content = new byte[stored.Length - NonceBytes - TagBytes];
        using var aes = new AesGcm(_key, TagBytes);
        try
        {
            aes.Decrypt(stored.AsSpan(0, NonceBytes), stored.AsSpan(NonceBytes + TagBytes), stored.AsSpan(NonceBytes, TagBytes), content, Context(applicationId));
            return content;
        }
        catch (AuthenticationTagMismatchException)
        {
            return null;
        }
    }

    private static byte[] Context(long applicationId) => Encoding.ASCII.GetBytes(applicationId.ToString(CultureInfo.InvariantCulture));
}
