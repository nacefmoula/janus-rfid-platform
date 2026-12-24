using System.Security.Cryptography;
using System.Text;

namespace Janus.Api.Security;

/// <summary>
/// Désigne un navigateur qui s'est déjà connecté (OWASP, « device cookies »). Il n'ouvre rien : il donne à ce navigateur son propre
/// compteur d'échecs, que les erreurs d'un inconnu ne touchent pas. Une valeur au hasard, illisible par la page.
/// </summary>
public static class DeviceCookie
{
    /// <summary>Nom du cookie.</summary>
    public const string Name = "__Host-janus-device";
    private const int Bytes = 32;
    // Les navigateurs ne gardent pas un cookie plus de 400 jours.
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(400);

    /// <summary>Empreinte de l'appareil présenté ; null s'il n'y en a pas.</summary>
    public static string? ReadHash(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Cookies.TryGetValue(Name, out var value) && value is { Length: Bytes * 2 } && value.All(char.IsAsciiHexDigit) ? HashOf(value) : null;
    }

    /// <summary>Garde l'appareil présenté, ou en désigne un nouveau ; rend son empreinte.</summary>
    public static string Keep(HttpRequest request, HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        var value = ReadHash(request) is null ? Convert.ToHexString(RandomNumberGenerator.GetBytes(Bytes)) : request.Cookies[Name]!;
        response.Cookies.Append(Name, value, new CookieOptions
        {
            HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/", IsEssential = true, MaxAge = Lifetime
        });
        return HashOf(value);
    }

    /// <summary>Empreinte d'un téléphone, à partir de celle de sa clé.</summary>
    public static string HashOfPhone(string keyThumbprint) => HashOf("dpop:" + keyThumbprint);

    private static string HashOf(string value) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(value)));
}
