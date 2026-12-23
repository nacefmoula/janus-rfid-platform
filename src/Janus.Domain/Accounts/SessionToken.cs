using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Janus.Domain.Accounts;

/// <summary>
/// Jeton d'une session de compte : « js_ » (site) ou « jm_ » (application mobile, ADR-014) + 32 octets aléatoires. Seule son
/// empreinte SHA-256 est en base. Le jeton anti-CSRF
/// en est dérivé : il est rendu à la page, jamais au navigateur sous forme de cookie, et ne permet pas de retrouver la session.
/// </summary>
public static class SessionToken
{
    /// <summary>Préfixe (détection de fuite par les scanners de secrets).</summary>
    public const string Prefix = "js_";
    /// <summary>Préfixe d'une session mobile : un jeton de téléphone n'a jamais la forme d'un cookie, ni l'inverse.</summary>
    public const string MobilePrefix = "jm_";
    /// <summary>Longueur exacte d'un jeton.</summary>
    public const int Length = 46;

    /// <summary>Durée d'inactivité après laquelle la session est fermée.</summary>
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(30);
    /// <summary>Durée totale d'une session : une journée de travail, jamais plus.</summary>
    public static readonly TimeSpan AbsoluteTimeout = TimeSpan.FromHours(10);

    /// <summary>Génère un jeton.</summary>
    public static string Generate(string prefix = Prefix) => prefix + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    /// <summary>Indique qu'un texte a la forme d'un jeton (évite une requête en base pour n'importe quel cookie).</summary>
    public static bool HasValidShape(string? token, string prefix = Prefix) =>
        token is { Length: Length } && token.StartsWith(prefix, StringComparison.Ordinal) && Base64Url.IsValid(token.AsSpan(prefix.Length));

    /// <summary>Empreinte stockée, en hexadécimal majuscule.</summary>
    public static string ComputeHash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>Jeton anti-CSRF de la session.</summary>
    public static string CsrfToken(string token) =>
        Base64Url.EncodeToString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(token), "janus:csrf:v1"u8));
}
