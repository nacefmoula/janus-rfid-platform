using System.Globalization;
using System.Security.Claims;
using Janus.Api.Features.Accounts;
using Janus.Api.Features.Network;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain.Organizations;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Travellers;

/// <summary>
/// Accès d'un voyageur à son espace, donné au guichet ou par le responsable après contrôle de l'identité. L'identifiant ne porte
/// aucune donnée personnelle. Redemander l'accès d'un client qui en a déjà un remet un mot de passe provisoire et ferme ses sessions.
/// <para>
/// Un guichetier pourrait s'en servir pour entrer chez un client. Trois freins : le motif est demandé et journalisé, l'ancien appareil
/// apprend que l'accès a été remis, et les trajets d'avant ne sont plus montrés. Retirer une double vérification revient au responsable.
/// </para>
/// </summary>
public static class TravellerAccessEndpoints
{
    /// <summary>Enregistre la route.</summary>
    public static IEndpointRouteBuilder MapTravellerAccessEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/organizations/{organizationCode}/holders/{holderId:long}/account", GiveAccessAsync)
            .RequireAuthorization(AccountPermissions.HoldersManage)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);
        return endpoints;
    }

    /// <summary>Identifiant d'un voyageur : le numéro de son dossier.</summary>
    internal static string LoginOf(long holderId) => string.Create(CultureInfo.InvariantCulture, $"{AccountLogins.TravellerPrefix}{holderId}");

    private static async Task<IResult> GiveAccessAsync(
        string organizationCode, long holderId, TravellerAccessRequest? request, HttpContext http, ClaimsPrincipal user, [AsParameters] AccountServices services, CancellationToken cancellationToken)
    {
        var (db, configuration, passwords, _, strangers, timeProvider) = services;
        if (request?.Reason is not { } reason || !AccessReasons.All.Contains(reason))
            return Results.BadRequest(new { error = "invalid_reason", message = $"reason must be one of: {string.Join(", ", AccessReasons.All)}." });
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        if (organization.Status == OrganizationStatus.Suspended)
            return Results.Conflict(new { error = "organization_suspended", message = "Accounts cannot be created in a suspended organization." });
        var temporary = PasswordRules.GenerateTemporary();
        if (await passwords.CreateAsync(temporary, cancellationToken) is not { } hash)
            return AccountTransaction.Busy();

        var actor = ReferentialTransaction.ActorOf(user);
        var transaction = new AccountTransaction(db, configuration);
        return await transaction.RunAsync(async () =>
        {
            // Le client est verrouillé : un effacement et une remise d'accès ne se croisent pas.
            var holder = await db.Holders.FromSqlInterpolated($"SELECT * FROM \"Holders\" WHERE \"Id\" = {holderId} AND \"OrganizationId\" = {organization.Id} FOR UPDATE")
                .AsNoTracking().SingleOrDefaultAsync(cancellationToken);
            if (holder is null)
                return (Results.NotFound(new { error = "holder_not_found" }), false);
            if (holder.ErasedAt is not null)
                return (Results.Conflict(new { error = "holder_erased", message = "This holder was erased." }), false);
            var now = timeProvider.GetUtcNow();
            var existingId = await db.Accounts.AsNoTracking().Where(a => a.HolderId == holderId).Select(a => (long?)a.Id).SingleOrDefaultAsync(cancellationToken);
            var account = existingId is { } id ? await transaction.LockAsync(id, cancellationToken) : null;
            if (account is null)
            {
                account = new Account
                {
                    OrganizationId = organization.Id, HolderId = holderId, Login = LoginOf(holderId), Role = AccountRoles.Traveller, Status = AccountStatus.Active,
                    PasswordHash = hash, PasswordChangedAt = now, MustChangePassword = true, AccessGivenAt = now, CreatedAt = now, CreatedBy = actor
                };
                db.Accounts.Add(account);
                await db.SaveChangesAsync(cancellationToken);
                transaction.Audit(account, AccountAuditActions.Created, actor, now);
            }
            else if (reason == AccessReasons.FirstAccess)
                return (Results.Conflict(new { error = "access_already_given", message = "This holder already has an access. Give the reason for a new one." }), false);
            else if (account.SecondFactorEnabledAt is not null && !user.HasClaim(JanusClaims.Permission, AccountPermissions.AccountsManage))
                return (Results.Conflict(new { error = "manager_required", message = "This access has a second factor. Only a manager can remove it." }), false);
            else
            {
                account.Status = AccountStatus.Active;
                account.PasswordHash = hash;
                account.PasswordChangedAt = now;
                account.MustChangePassword = true;
                account.SecondFactorSecret = null;
                account.SecondFactorEnabledAt = null;
                account.SecondFactorLastStep = null;
                account.FailedAttempts = 0;
                account.LockedUntil = null;
                account.AccessGivenAt = now;
                strangers.Forget(account.Id);
                await transaction.CloseSessionsAsync(account.Id, SessionEndReasons.AccessReset, now, cancellationToken);
                transaction.Audit(account, AccountAuditActions.AccessReset, actor, now, reason);
            }
            await db.SaveChangesAsync(cancellationToken);
            http.Response.Headers.CacheControl = "no-store";
            return (Results.Json(new TravellerAccessResult(account.Login, temporary), statusCode: StatusCodes.Status201Created), true);
        }, cancellationToken);
    }
}
