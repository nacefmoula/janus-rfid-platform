using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Janus.Domain.Accounts;

/// <summary>
/// Empreinte d'un mot de passe : PBKDF2-HMAC-SHA512, 220 000 tours (OWASP), sel aléatoire de 16 octets, sortie de 32 octets.
/// Format versionné <c>v1$tours$sel$empreinte</c> (base64) : durcir le coût ne casse aucun mot de passe existant, l'empreinte
/// est recalculée à la connexion suivante (<see cref="NeedsRehash"/>).
/// </summary>
public static class PasswordHash
{
    /// <summary>Nombre de tours des nouvelles empreintes.</summary>
    public const int Iterations = 220_000;
    /// <summary>Longueur maximale stockée.</summary>
    public const int MaxLength = 128;

    private const string Version = "v1";
    private const int SaltBytes = 16;
    private const int HashBytes = 32;
    private const int MaxAcceptedIterations = 5_000_000;

    /// <summary>Empreinte d'un mot de passe qui n'existe pas : sert à répondre dans le même temps pour un compte inconnu.</summary>
    public static string Decoy { get; } = Create(Convert.ToHexString(RandomNumberGenerator.GetBytes(16)));

    /// <summary>Calcule l'empreinte d'un mot de passe.</summary>
    public static string Create(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        return string.Join('$', Version, Iterations.ToString(CultureInfo.InvariantCulture), Convert.ToBase64String(salt), Convert.ToBase64String(Derive(password, salt, Iterations)));
    }

    /// <summary>Compare en temps constant ; false pour une empreinte illisible.</summary>
    public static bool Verify(string password, string stored)
    {
        ArgumentNullException.ThrowIfNull(password);
        if (!TryParse(stored, out var iterations, out var salt, out var expected))
            return false;
        return CryptographicOperations.FixedTimeEquals(Derive(password, salt, iterations), expected);
    }

    /// <summary>Indique qu'une empreinte valide a été calculée avec moins de tours que la règle actuelle.</summary>
    public static bool NeedsRehash(string stored) => !TryParse(stored, out var iterations, out _, out _) || iterations < Iterations;

    private static byte[] Derive(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(PasswordRules.Canonical(password)), salt, iterations, HashAlgorithmName.SHA512, HashBytes);

    private static bool TryParse(string? stored, out int iterations, out byte[] salt, out byte[] hash)
    {
        iterations = 0;
        salt = hash = [];
        var parts = stored?.Split('$');
        if (parts is not [Version, _, _, _]
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out iterations)
            || iterations is < 1 or > MaxAcceptedIterations)
            return false;
        var saltBuffer = new byte[64];
        var hashBuffer = new byte[64];
        if (!Convert.TryFromBase64String(parts[2], saltBuffer, out var saltLength) || !Convert.TryFromBase64String(parts[3], hashBuffer, out var hashLength)
            || saltLength != SaltBytes || hashLength != HashBytes)
            return false;
        salt = saltBuffer[..saltLength];
        hash = hashBuffer[..hashLength];
        return true;
    }
}
