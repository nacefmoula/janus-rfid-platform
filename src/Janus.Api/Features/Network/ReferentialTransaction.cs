using System.Globalization;
using System.Security.Claims;
using Janus.Api.Configuration;
using Janus.Api.Infrastructure.Persistence;
using Janus.Domain;
using Janus.Domain.Network;
using Janus.Domain.Organizations;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Janus.Api.Features.Network;

/// <summary>
/// Écriture du référentiel d'une organisation (lot 7.1a) : transaction courte, timeouts bornés, et verrou consultatif
/// transactionnel par organisation. Les publications d'une même organisation sont ainsi sérialisées : un contrôle d'état
/// (version de base, jour déjà férié) puis l'insertion ne peuvent pas être entrelacés avec une autre publication.
/// </summary>
internal static class ReferentialTransaction
{
    /// <summary>Première clé du verrou consultatif (lot 7.1) ; la seconde est l'identifiant de l'organisation.</summary>
    private const int ReferentialLockKey = 20261209;

    /// <summary>
    /// Exécute <paramref name="action"/> pour l'organisation <paramref name="organizationCode"/>. Le résultat n'est engagé
    /// que s'il est un 2xx ; un 4xx métier est renvoyé après ROLLBACK. 23505 → réponse de <paramref name="uniqueViolation"/> ;
    /// 55P03 / 57014 → 503. Sans <paramref name="serializeOrganization"/>, le verrou consultatif de l'organisation n'est pas
    /// pris : l'action verrouille elle-même les lignes qu'elle modifie (porteurs, lot 7.1c).
    /// </summary>
    public static async Task<IResult> RunAsync(
        JanusDbContext db,
        IConfiguration configuration,
        string organizationCode,
        Func<Organization, Task<IResult>> action,
        CancellationToken cancellationToken,
        Func<string?, IResult?>? uniqueViolation = null,
        bool serializeOrganization = true)
    {
        var orgCode = OrganizationCodes.Normalize(organizationCode);
        if (!OrganizationCodes.IsValidOrganizationCode(orgCode))
            return Results.BadRequest(new { error = "invalid_organization_code", message = "Invalid organization code." });

        var lockTimeoutMs = ConfigurationReader.GetClampedInt(configuration, "Database:LockTimeoutMs", "DATABASE_LOCK_TIMEOUT_MS", 5000, 50, 60000);
        var statementTimeoutMs = ConfigurationReader.GetClampedInt(configuration, "Database:StatementTimeoutMs", "DATABASE_STATEMENT_TIMEOUT_MS", 10000, 100, 120000);

        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellationToken);
        try
        {
            await PostgresTransactions.ApplyTimeoutsAsync(db, lockTimeoutMs, statementTimeoutMs);
            var organization = await db.Organizations.AsNoTracking().SingleOrDefaultAsync(o => o.Code == orgCode, cancellationToken);
            IResult result;
            if (organization is null)
                result = Results.NotFound(new { error = "organization_not_found" });
            else if (organization.Status == OrganizationStatus.Suspended)
                result = Results.Conflict(new { error = "organization_suspended", message = "The referential of a suspended organization cannot change." });
            else
            {
                if (serializeOrganization)
                    await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({ReferentialLockKey}, {organization.Id})", cancellationToken);
                result = await action(organization);
            }

            if (result is IStatusCodeHttpResult { StatusCode: >= 200 and < 300 })
                await tx.CommitAsync(CancellationToken.None);
            else
                await tx.RollbackAsync(CancellationToken.None);
            return result;
        }
        catch (DbUpdateException ex) when (PostgresErrors.TryGetSqlState(ex) == PostgresErrors.UniqueViolation
                                           && uniqueViolation?.Invoke((ex.InnerException as PostgresException)?.ConstraintName) is { } conflict)
        {
            await tx.RollbackAsync(CancellationToken.None);
            return conflict;
        }
        catch (Exception ex) when (PostgresErrors.TryGetSqlState(ex) is PostgresErrors.LockNotAvailable or PostgresErrors.QueryCanceled)
        {
            await tx.RollbackAsync(CancellationToken.None);
            return Results.Json(new { error = "database_busy", message = "The referential is temporarily locked. Please retry." }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    /// <summary>Organisation lue sans transaction (routes de lecture) : null et la réponse d'erreur si elle est invalide ou inconnue.</summary>
    public static async Task<(Organization? Organization, IResult? Error)> FindOrganizationAsync(JanusDbContext db, string organizationCode, CancellationToken cancellationToken)
    {
        var orgCode = OrganizationCodes.Normalize(organizationCode);
        if (!OrganizationCodes.IsValidOrganizationCode(orgCode))
            return (null, Results.BadRequest(new { error = "invalid_organization_code", message = "Invalid organization code." }));
        var organization = await db.Organizations.AsNoTracking().SingleOrDefaultAsync(o => o.Code == orgCode, cancellationToken);
        return organization is null ? (null, Results.NotFound(new { error = "organization_not_found" })) : (organization, null);
    }

    /// <summary>Motif d'audit normalisé, ou null s'il est absent ou trop long.</summary>
    public static string? NormalizeReason(string? reason)
    {
        var trimmed = reason?.Trim();
        return string.IsNullOrEmpty(trimmed) || trimmed.Length > JanusSchemaLimits.AuditReasonMaxLength ? null : trimmed;
    }

    /// <summary>Réponse 400 pour un motif invalide.</summary>
    public static IResult InvalidReason() =>
        Results.BadRequest(new { error = "invalid_reason", message = $"A reason (1 to {JanusSchemaLimits.AuditReasonMaxLength} characters) is required." });

    /// <summary>
    /// Lit une journée yyyy-MM-dd (route ou chaîne de requête), de 1900 à 2199 : au-delà, un décalage d'un jour ou de fuseau sortirait
    /// du calendrier.
    /// </summary>
    public static bool TryParseDay(string? text, out DateOnly day) =>
        DateOnly.TryParseExact(text?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day) && day.Year is >= 1900 and < 2200;

    /// <summary>Réponse HTTP d'un refus du domaine : 409 pour un conflit d'état, 404 pour la ressource de la route absente, 400 sinon (y compris une référence inconnue dans le corps).</summary>
    public static IResult Refused(NetworkRefusal refusal, object? extra = null)
    {
        var body = extra is null
            ? (object)new { error = refusal.Code, message = refusal.Message }
            : new { error = refusal.Code, message = refusal.Message, detail = extra };
        return refusal.Code switch
        {
            LineVersionRules.StaleVersion or "holiday_exists" or "line_code_taken" or "profile_code_taken" or "product_code_taken" => Results.Conflict(body),
            "holiday_not_found" or "line_not_found" => Results.NotFound(body),
            _ => Results.BadRequest(body)
        };
    }

    /// <summary>Acteur authentifié (jamais lu dans le corps JSON).</summary>
    public static string ActorOf(ClaimsPrincipal user) =>
        user.Identity?.Name ?? user.FindFirstValue(ClaimTypes.NameIdentifier) ?? "ADMIN";
}
