using System.Globalization;
using System.Security.Claims;

namespace Janus.Api.Security;

/// <summary>Claims propres à JANUS portés par le principal authentifié.</summary>
public static class JanusClaims
{
    /// <summary>Droit (<see cref="Janus.Domain.Accounts.AccountPermissions"/>).</summary>
    public const string Permission = "permission";
    /// <summary>Identifiant de l'organisation d'un équipement ou d'un compte.</summary>
    public const string OrganizationId = "janus:organization_id";
    /// <summary>Code de l'organisation d'un équipement ou d'un compte.</summary>
    public const string OrganizationCode = "janus:organization_code";
    /// <summary>Identifiant du compte (absent pour un équipement ou un jeton de configuration).</summary>
    public const string AccountId = "janus:account_id";
    /// <summary>Session du compte.</summary>
    public const string SessionId = "janus:session_id";
    /// <summary>Étape que la personne doit terminer avant d'utiliser ses droits.</summary>
    public const string PendingStep = "janus:pending_step";
    /// <summary>Application qui a ouvert la session (<see cref="Janus.Domain.Accounts.SessionClients"/>).</summary>
    public const string SessionClient = "janus:session_client";

    /// <summary>Organisation de l'équipement ou du compte ; null pour une identité de plateforme (administrateur, collecteur).</summary>
    public static int? GetOrganizationId(ClaimsPrincipal user) => (int?)ReadLong(user, OrganizationId);

    /// <summary>Compte connecté ; null pour un équipement ou un jeton de configuration.</summary>
    public static long? GetAccountId(ClaimsPrincipal user) => ReadLong(user, AccountId);

    /// <summary>Session du compte connecté.</summary>
    public static long? GetSessionId(ClaimsPrincipal user) => ReadLong(user, SessionId);

    /// <summary>Application de la session ; null sans session de compte.</summary>
    public static string? GetSessionClient(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.FindFirstValue(SessionClient);
    }

    /// <summary>Société imposée à une identité : la sienne, aucune (-1) si elle n'en a pas, ou null pour l'administrateur qui voit tout.</summary>
    public static int? OrganizationFilter(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.IsInRole(JanusRoles.Admin) ? null : GetOrganizationId(user) ?? -1;
    }

    /// <summary>
    /// Indique qu'une donnée de l'organisation <paramref name="organizationId"/> est visible par <paramref name="user"/>. Fermé par
    /// défaut : sans société, seul le jeton d'administration voit la donnée. À appeler dans toute route dont l'adresse ne porte
    /// pas la société.
    /// </summary>
    public static bool CanSee(ClaimsPrincipal user, int organizationId) => OrganizationFilter(user) is not { } filter || filter == organizationId;

    private static long? ReadLong(ClaimsPrincipal user, string type)
    {
        ArgumentNullException.ThrowIfNull(user);
        return long.TryParse(user.FindFirstValue(type), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : null;
    }
}
