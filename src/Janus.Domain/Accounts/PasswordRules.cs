using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Janus.Domain.Accounts;

/// <summary>
/// Règles d'un mot de passe choisi (NIST SP 800-63B-4) : une longueur, une liste de refus, et rien d'autre. Pas de règle de
/// composition ni de changement périodique : elles poussent à des mots de passe prévisibles.
/// </summary>
public static class PasswordRules
{
    /// <summary>Longueur minimale, en caractères affichés.</summary>
    public const int MinLength = 15;
    /// <summary>Longueur maximale : assez pour une phrase, trop courte pour servir à saturer le serveur.</summary>
    public const int MaxLength = 128;

    /// <summary>Mots de passe courants d'au moins 15 caractères et phrases d'exemple : refusés en entier, comme le demande le NIST.</summary>
    private static readonly HashSet<string> Refused = new(StringComparer.Ordinal)
    {
        "123456789012345", "1234567890123456", "12345678901234567890", "qwertyuiopasdfgh", "azertyuiopqsdfgh", "azertyuiopqsdfghjklm",
        "qwertyuiopasdfghjklzxcvbnm", "azertyuiopqsdfghjklmwxcvbn", "motdepassemotdepasse", "passwordpassword", "password123456789",
        "motdepasse123456", "iloveyouiloveyou", "administrateur123", "administrator123", "correcthorsebatterystaple", "jenesaispasquoimettre",
        "bienvenuebienvenue", "changezmoichangezmoi", "local-dev-password-change-me"
    };

    /// <summary>
    /// Contrôle un mot de passe choisi. Retourne null s'il est accepté, sinon le code de refus (<c>password_too_short</c>,
    /// <c>password_too_long</c>, <c>password_too_common</c>, <c>password_too_simple</c>, <c>password_contains_login</c>).
    /// </summary>
    public static string? Validate(string? password, string login)
    {
        ArgumentNullException.ThrowIfNull(login);
        if (string.IsNullOrEmpty(password))
            return "password_too_short";
        if (password.Length > MaxLength)
            return "password_too_long";
        var length = new StringInfo(password).LengthInTextElements;
        if (length < MinLength)
            return "password_too_short";
        var comparable = Comparable(password);
        if (Refused.Contains(comparable))
            return "password_too_common";
        if (comparable.Replace(login, "", StringComparison.Ordinal).Length < 8)
            return "password_contains_login";
        // Un seul motif répété (« aaaa… », « abcabcabc… ») : la longueur ne protège plus.
        return comparable.Distinct().Count() < 5 || IsRepetition(comparable) ? "password_too_simple" : null;
    }

    /// <summary>Forme canonique avant empreinte : la même phrase tapée sur deux claviers donne la même empreinte.</summary>
    public static string Canonical(string password) => password.Normalize(NormalizationForm.FormKC);

    /// <summary>
    /// Mot de passe provisoire à remettre à la personne : cinq groupes de quatre caractères sans ambiguïté (ni 0/o, ni 1/l),
    /// soit 99 bits d'aléa. Il doit être changé à la première connexion.
    /// </summary>
    public static string GenerateTemporary()
    {
        const string alphabet = "abcdefghjkmnpqrstuvwxyz23456789";
        var characters = RandomNumberGenerator.GetItems<char>(alphabet, 20);
        return string.Join('-', characters.Chunk(4).Select(group => new string(group)));
    }

    private static string Comparable(string password) => Canonical(password).ToLowerInvariant().Trim();

    private static bool IsRepetition(string text)
    {
        for (var size = 1; size <= text.Length / 2; size++)
        {
            if (text == Repeat(text[..size], text.Length))
                return true;
        }
        return false;
    }

    private static string Repeat(string pattern, int length)
    {
        if (pattern.Length == 0)
            return "";
        var builder = new StringBuilder(length + pattern.Length);
        while (builder.Length < length)
            builder.Append(pattern);
        return builder.ToString(0, length);
    }
}
