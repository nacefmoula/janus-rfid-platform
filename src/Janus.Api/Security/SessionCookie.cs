using Janus.Domain.Accounts;

namespace Janus.Api.Security;

/// <summary>
/// Cookie de session : illisible par la page (<c>HttpOnly</c>), envoyé seulement en HTTPS ou vers localhost (<c>Secure</c>),
/// jamais depuis un autre site (<c>SameSite=Strict</c>), et lié à cet hôte exact (préfixe <c>__Host-</c>).
/// </summary>
public static class SessionCookie
{
    /// <summary>Nom du cookie.</summary>
    public const string Name = "__Host-janus";
    /// <summary>En-tête anti-CSRF exigé sur toute écriture faite avec le cookie.</summary>
    public const string CsrfHeader = "X-Janus-Csrf";

    /// <summary>Jeton de session présenté, s'il en a la forme.</summary>
    public static string? Read(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Cookies.TryGetValue(Name, out var token) && SessionToken.HasValidShape(token) ? token : null;
    }

    /// <summary>Pose le cookie : sans date de fin, il disparaît avec le navigateur ; le serveur garde sa propre limite.</summary>
    public static void Write(HttpResponse response, string token)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Cookies.Append(Name, token, Options());
    }

    /// <summary>Retire le cookie.</summary>
    public static void Clear(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Cookies.Delete(Name, Options());
    }

    private static CookieOptions Options() => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Path = "/",
        IsEssential = true
    };
}
