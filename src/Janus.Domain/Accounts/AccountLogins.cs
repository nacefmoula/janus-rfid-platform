using System.Text;

namespace Janus.Domain.Accounts;

/// <summary>
/// Identifiants de connexion : minuscules ASCII, chiffres, point, tiret et soulignement, de 3 à 64 caractères, commençant et
/// finissant par une lettre ou un chiffre. Même règle en base (<c>CK_Accounts_Login</c>).
/// </summary>
public static class AccountLogins
{
    /// <summary>Longueur minimale.</summary>
    public const int MinLength = 3;
    /// <summary>Longueur maximale.</summary>
    public const int MaxLength = 64;
    /// <summary>Longueur maximale du nom affiché.</summary>
    public const int DisplayNameMaxLength = 80;

    /// <summary>Début de l'identifiant d'un voyageur, suivi du numéro de son dossier.</summary>
    public const string TravellerPrefix = "voyageur-";

    /// <summary>
    /// Identifiants qu'un agent ne peut pas prendre : ceux des voyageurs, donnés par la plateforme, et les noms que le journal utilise
    /// pour ses propres actions.
    /// </summary>
    public static bool IsReserved(string login)
    {
        ArgumentNullException.ThrowIfNull(login);
        return login is "system" or "admin" or "janus" or "root"
            || (login.StartsWith(TravellerPrefix, StringComparison.Ordinal) && login.Skip(TravellerPrefix.Length).All(char.IsAsciiDigit));
    }

    /// <summary>Normalise un identifiant saisi (espaces retirés, minuscules) ; null s'il est vide.</summary>
    public static string? Normalize(string? login) => string.IsNullOrWhiteSpace(login) ? null : login.Trim().ToLowerInvariant();

    /// <summary>Indique si un identifiant normalisé est valide.</summary>
    public static bool IsValid(string? login) =>
        login is { Length: >= MinLength and <= MaxLength } && IsAlphanumeric(login[0]) && IsAlphanumeric(login[^1])
        && login.All(c => IsAlphanumeric(c) || c is '.' or '-' or '_');

    /// <summary>Nom affiché normalisé ; null s'il est vide, trop long ou s'il contient un caractère invisible.</summary>
    public static string? NormalizeDisplayName(string? name)
    {
        var trimmed = name?.Trim().Normalize(NormalizationForm.FormC);
        return string.IsNullOrEmpty(trimmed) || trimmed.Length > DisplayNameMaxLength || trimmed.Any(ShortText.IsForbidden) ? null : trimmed;
    }

    private static bool IsAlphanumeric(char c) => c is (>= 'a' and <= 'z') or (>= '0' and <= '9');
}
