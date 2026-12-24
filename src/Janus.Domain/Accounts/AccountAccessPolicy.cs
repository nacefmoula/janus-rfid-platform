using Janus.Domain.Organizations;

namespace Janus.Domain.Accounts;

/// <summary>Règle d'accès d'une session reconnue. Ordre : session, compte, société.</summary>
public static class AccountAccessPolicy
{
    /// <summary>
    /// Raison bornée d'un refus (métriques, code d'erreur 401), ou null si l'accès est ouvert. <paramref name="organizationStatus"/>
    /// est null pour un compte de la plateforme.
    /// </summary>
    public static string? Refusal(AccountSession session, AccountStatus accountStatus, OrganizationStatus? organizationStatus, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(session);
        // Celui qui tenait la session l'apprend : si la remise d'accès ne vient pas de lui, il peut réagir.
        if (session is { RevokedAt: not null, EndReason: SessionEndReasons.AccessReset })
            return "access_reset";
        if (!session.IsOpen(now))
            return "session_ended";
        if (accountStatus != AccountStatus.Active)
            return "session_ended";
        return organizationStatus == OrganizationStatus.Suspended ? "organization_suspended" : null;
    }

    /// <summary>
    /// Étape que la personne doit terminer avant d'utiliser ses droits : <c>password_change_required</c>, puis
    /// <c>second_factor_required</c> ; null si rien n'est attendu.
    /// </summary>
    public static string? PendingStep(string role, bool mustChangePassword, bool secondFactorEnabled, bool secondFactorEnforced)
    {
        if (mustChangePassword)
            return "password_change_required";
        return secondFactorEnforced && !secondFactorEnabled && AccountRoles.SecondFactorRequired.Contains(role) ? "second_factor_required" : null;
    }
}
