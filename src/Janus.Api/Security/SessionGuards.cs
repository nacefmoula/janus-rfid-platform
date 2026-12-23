using System.Security.Cryptography;
using System.Text;
using Janus.Api.Observability;
using Janus.Domain.Accounts;
using Janus.Domain.Organizations;

namespace Janus.Api.Security;

/// <summary>
/// Deux contrôles appliqués à toute requête d'un compte, avant le code de la route :
/// <list type="number">
/// <item><b>CSRF.</b> Une écriture faite avec le cookie doit porter le jeton propre à la session et ne pas venir d'un autre site.</item>
/// <item><b>Société.</b> Un compte n'atteint que les routes de sa propre société ; une autre répond comme si elle n'existait pas.</item>
/// </list>
/// Placés dans le pipeline, ils valent aussi pour une route ajoutée plus tard.
/// </summary>
public static class SessionGuards
{
    /// <summary>Paramètre de route qui porte le code de la société.</summary>
    public const string OrganizationRouteParameter = "organizationCode";

    /// <summary>Active les contrôles. À appeler après <c>UseAuthorization</c>.</summary>
    public static IApplicationBuilder UseJanusSessionGuards(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        if (JanusClaims.GetAccountId(context.User) is null)
        {
            await next(context);
            return;
        }
        // Une application mobile signe chaque demande : aucun navigateur ne l'envoie de lui-même.
        if (JanusClaims.GetSessionClient(context.User) == SessionClients.Web && IsWrite(context.Request.Method) && !HasValidCsrfToken(context.Request))
        {
            JanusMetrics.SecurityAuthzDenialsTotal.Add(1,
                new KeyValuePair<string, object?>("endpoint", SecurityPathHelper.NormalizeEndpoint(context.Request.Path)),
                new KeyValuePair<string, object?>("policy", "csrf"));
            await Results.Json(new { error = "csrf_rejected", message = "This request did not come from the application. Reload the page and try again." },
                statusCode: StatusCodes.Status403Forbidden).ExecuteAsync(context);
            return;
        }
        if (context.GetRouteValue(OrganizationRouteParameter) is string requested
            && context.User.FindFirst(JanusClaims.OrganizationCode)?.Value is { } own
            && OrganizationCodes.Normalize(requested) != own)
        {
            await Results.NotFound(new { error = "organization_not_found" }).ExecuteAsync(context);
            return;
        }
        await next(context);
    });

    private static bool IsWrite(string method) => !(HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method));

    private static bool HasValidCsrfToken(HttpRequest request)
    {
        // Sec-Fetch-Site est posé par le navigateur et ne peut pas être changé par une page ; absent des anciens navigateurs.
        if (request.Headers["Sec-Fetch-Site"].ToString() is { Length: > 0 } site && site is not "same-origin")
            return false;
        return SessionCookie.Read(request) is { } token
            && CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(request.Headers[SessionCookie.CsrfHeader].ToString()),
                Encoding.UTF8.GetBytes(SessionToken.CsrfToken(token)));
    }
}
