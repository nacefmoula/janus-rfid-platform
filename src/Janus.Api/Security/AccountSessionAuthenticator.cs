using System.Globalization;
using System.Security.Claims;
using Janus.Api.Configuration;
using Janus.Api.Infrastructure.Persistence;
using Janus.Domain.Accounts;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Security;

/// <summary>
/// Reconnaît la session d'un compte à partir de l'empreinte de son jeton. Aucun cache : une fermeture, une désactivation ou une
/// suspension prend effet à la requête suivante, sur toutes les instances.
/// </summary>
public sealed class AccountSessionAuthenticator(JanusDbContext db, AccountsSettings settings, TimeProvider timeProvider)
{
    /// <summary>Écart minimal entre deux écritures de la dernière activité.</summary>
    private static readonly TimeSpan ActivityPrecision = TimeSpan.FromMinutes(1);

    /// <summary>Principal de la session, ou la raison bornée du refus.</summary>
    /// <param name="token">Jeton présenté.</param>
    /// <param name="keyThumbprint">Clé du téléphone qui l'a présenté (ADR-014) ; null pour le cookie du site.</param>
    /// <param name="scheme">Schéma d'authentification.</param>
    /// <param name="cancellationToken">Arrêt demandé.</param>
    public async Task<(ClaimsPrincipal? Principal, string? Refusal)> AuthenticateAsync(string token, string? keyThumbprint, string scheme, CancellationToken cancellationToken)
    {
        var tokenHash = SessionToken.ComputeHash(token);
        var found = await (
            from session in db.AccountSessions.AsNoTracking()
            join account in db.Accounts.AsNoTracking() on session.AccountId equals account.Id
            join organization in db.Organizations.AsNoTracking() on account.OrganizationId equals organization.Id into organizations
            from organization in organizations.DefaultIfEmpty()
            where session.TokenHash == tokenHash
            select new { session, account, Organization = organization }).SingleOrDefaultAsync(cancellationToken);
        // Le jeton d'un téléphone ne vaut qu'avec la clé de ce téléphone, et celui du site qu'en cookie.
        if (found is null || found.session.DeviceKeyThumbprint != keyThumbprint)
            return (null, "invalid_token");

        var now = timeProvider.GetUtcNow();
        if (AccountAccessPolicy.Refusal(found.session, found.account.Status, found.Organization?.Status, now) is { } refusal)
            return (null, refusal);

        if (now - found.session.LastSeenAt >= ActivityPrecision)
        {
            await db.AccountSessions
                .Where(s => s.Id == found.session.Id && s.RevokedAt == null && s.LastSeenAt < now)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.LastSeenAt, now), cancellationToken);
        }
        return (CreatePrincipal(found.account, found.session, found.Organization?.Code, scheme), null);
    }

    private ClaimsPrincipal CreatePrincipal(Account account, AccountSession session, string? organizationCode, string scheme)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, account.Login),
            new(ClaimTypes.Name, account.Login),
            new(ClaimTypes.Role, account.Role),
            new(JanusClaims.AccountId, account.Id.ToString(CultureInfo.InvariantCulture)),
            new(JanusClaims.SessionId, session.Id.ToString(CultureInfo.InvariantCulture)),
            new(JanusClaims.SessionClient, session.Client)
        };
        if (account.OrganizationId is { } organizationId)
        {
            claims.Add(new Claim(JanusClaims.OrganizationId, organizationId.ToString(CultureInfo.InvariantCulture)));
            claims.Add(new Claim(JanusClaims.OrganizationCode, organizationCode!));
        }

        // Une étape en attente (mot de passe provisoire, second facteur) ne laisse que l'accès à son propre compte.
        var pending = AccountAccessPolicy.PendingStep(account.Role, account.MustChangePassword, account.SecondFactorEnabledAt is not null, settings.SecondFactorRequired);
        if (pending is not null)
            claims.Add(new Claim(JanusClaims.PendingStep, pending));
        var permissions = pending is null ? AccountPermissions.Of(account.Role) : [AccountPermissions.Self];
        claims.AddRange(permissions.Select(p => new Claim(JanusClaims.Permission, p)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, scheme));
    }
}
