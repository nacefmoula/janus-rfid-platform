using System.Security.Claims;
using Janus.Api.Configuration;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain;
using Janus.Domain.Accounts;
using Janus.Domain.Organizations;
using Janus.Domain.Terminals;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Terminals;

/// <summary>Demande de nouveaux identifiants par un équipement.</summary>
/// <param name="CertificateRequest">Demande de certificat PKCS#10 (PEM), signée par une clé ECDSA P-256 que l'équipement garde.</param>
public sealed record EquipmentCredentialRequest(string? CertificateRequest);

/// <summary>Nouveaux identifiants d'un équipement ; le jeton n'apparaît qu'ici.</summary>
/// <param name="Token">Nouveau jeton.</param>
/// <param name="TokenExpiresAt">Fin de validité du jeton.</param>
/// <param name="Certificate">Certificat client (PEM).</param>
/// <param name="CertificateExpiresAt">Fin de validité du certificat.</param>
/// <param name="Authority">Certificat de l'autorité qui l'a signé (PEM).</param>
/// <param name="ListsPublicKey">Clé publique qui signe les listes des bornes.</param>
/// <param name="PreviousValidUntil">Fin du délai laissé aux identifiants précédents.</param>
/// <param name="LastSequence">Dernier passage reçu de cette borne : avec un disque neuf, sa suite reprend après lui.</param>
public sealed record EquipmentCredentialResult(
    string Token, DateTimeOffset TokenExpiresAt, string Certificate, DateTimeOffset CertificateExpiresAt, string Authority, string ListsPublicKey, DateTimeOffset PreviousValidUntil,
    long LastSequence);

/// <summary>
/// Vie des identifiants d'un équipement (ADR-012). Il demande lui-même son premier certificat puis leur renouvellement ; un
/// responsable peut tout remettre à zéro et lui donner une nouvelle clé. Aucune ligne n'est modifiée : la suivante remplace.
/// </summary>
public static class EquipmentCredentialEndpoints
{
    /// <summary>
    /// Renouvellements permis par heure à un équipement. Un seul suffit pour des mois ; au-delà, il est en panne ou volé, et chaque ligne
    /// reste pour toujours.
    /// </summary>
    public const int RenewalsPerHour = 20;

    /// <summary>Enregistre les routes.</summary>
    public static IEndpointRouteBuilder MapEquipmentCredentialEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/equipment/me/credentials", RenewAsync)
            .RequireAuthorization(JanusPolicies.EquipmentSelf)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);
        endpoints.MapPost("/api/terminals/{terminalCode}/credentials", ResetAsync)
            .RequireAuthorization(AccountPermissions.EquipmentManage)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);
        return endpoints;
    }

    private static async Task<IResult> RenewAsync(
        EquipmentCredentialRequest request, HttpContext http, ClaimsPrincipal user, JanusDbContext db, IConfiguration configuration,
        EquipmentCertificateAuthority authority, ListSigner signer, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var code = user.Identity!.Name!;
        var organizationCode = user.FindFirstValue(JanusClaims.OrganizationCode)!;
        if (!authority.TryIssue(request.CertificateRequest, code, organizationCode, now, out var certificate))
            return Results.BadRequest(new { error = "invalid_certificate_request", message = "certificateRequest must be a PKCS#10 request in PEM format, signed with an ECDSA P-256 key." });

        return await TerminalEndpoints.InTransactionAsync(db, configuration, async () =>
        {
            var terminal = await LockAsync(db, code, cancellationToken);
            if (terminal is not { Status: TerminalStatus.Active })
                return Results.Conflict(new { error = "terminal_already_revoked", message = "This terminal is revoked." });
            // Une nouvelle clé remet le compte à zéro : ce qu'un voleur a demandé avant elle ne retient pas la vraie borne.
            var lastKey = await db.EquipmentCredentials.Where(c => c.TerminalId == terminal.Id && c.Kind == EquipmentCredentialKinds.Reset).MaxAsync(c => (long?)c.Id, cancellationToken) ?? 0;
            if (await db.EquipmentCredentials.CountAsync(c => c.TerminalId == terminal.Id && c.Kind == EquipmentCredentialKinds.Renewed && c.Id > lastKey && c.IssuedAt > now.AddHours(-1), cancellationToken) >= RenewalsPerHour)
            {
                http.Response.Headers.RetryAfter = "3600";
                return Results.Json(new { error = "too_many_renewals", message = "This equipment asked for too many credentials. Retry in an hour." }, statusCode: StatusCodes.Status429TooManyRequests);
            }
            var hasCertificate = await db.EquipmentCredentials.AsNoTracking().Where(c => c.TerminalId == terminal.Id)
                .OrderByDescending(c => c.Id).Select(c => c.CertificateThumbprint != null).FirstOrDefaultAsync(cancellationToken);

            var token = Issue(db, terminal, EquipmentCredentialKinds.Renewed, configuration, code, now, certificate);
            Audit(db, terminal, TerminalAuditActions.CredentialsRenewed, token.ExpiresAt, code, reason: null, now);
            await db.SaveChangesAsync(cancellationToken);

            var lastSequence = await db.EdgePassages.AsNoTracking().Where(p => p.TerminalId == code).MaxAsync(p => (long?)p.Sequence, cancellationToken) ?? 0;

            NoStore(http);
            var overlap = hasCertificate ? EquipmentCredentialPolicy.RenewalOverlap : EquipmentCredentialPolicy.EnrollmentOverlap;
            return Results.Ok(new EquipmentCredentialResult(token.Value, token.ExpiresAt, certificate.Pem, certificate.NotAfter, authority.AuthorityPem, signer.PublicKey, now + overlap, lastSequence));
        }, cancellationToken);
    }

    private static async Task<IResult> ResetAsync(
        string terminalCode, TerminalRevokeRequest request, HttpContext http, ClaimsPrincipal user, JanusDbContext db, IConfiguration configuration,
        TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var code = OrganizationCodes.Normalize(terminalCode);
        if (!OrganizationCodes.IsValidTerminalCode(code))
            return Results.BadRequest(new { error = "invalid_terminal_code", message = "Invalid terminal code." });
        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > JanusSchemaLimits.AuditReasonMaxLength)
            return Results.BadRequest(new { error = "invalid_reason", message = $"A reason (1 to {JanusSchemaLimits.AuditReasonMaxLength} characters) is required." });
        var actor = TerminalEndpoints.ActorOf(user);

        return await TerminalEndpoints.InTransactionAsync(db, configuration, async () =>
        {
            var terminal = await LockAsync(db, code!, cancellationToken);
            if (terminal is null || !JanusClaims.CanSee(user, terminal.OrganizationId))
                return Results.NotFound(new { error = "terminal_not_found" });
            if (terminal.Status == TerminalStatus.Revoked)
                return Results.Conflict(new { error = "terminal_already_revoked", message = "This terminal is revoked: enroll another one." });

            var now = timeProvider.GetUtcNow();
            var token = Issue(db, terminal, EquipmentCredentialKinds.Reset, configuration, actor, now, certificate: null);
            Audit(db, terminal, TerminalAuditActions.CredentialsReset, token.ExpiresAt, actor, reason, now);
            await db.SaveChangesAsync(cancellationToken);
            var organizationCode = await db.Organizations.AsNoTracking().Where(o => o.Id == terminal.OrganizationId).Select(o => o.Code).SingleAsync(cancellationToken);

            NoStore(http);
            return Results.Ok(new TerminalEnrollmentResult(terminal.Code, organizationCode, terminal.EquipmentType, terminal.Label, terminal.Status.ToString(),
                token.ExpiresAt, terminal.CreatedAt, token.Value));
        }, cancellationToken);
    }

    /// <summary>Verrou de ligne : deux demandes concurrentes se suivent, et une révocation ne passe jamais entre les deux.</summary>
    private static Task<Terminal?> LockAsync(JanusDbContext db, string code, CancellationToken cancellationToken) =>
        db.Terminals.FromSqlInterpolated($"SELECT * FROM \"Terminals\" WHERE \"Code\" = {code} FOR UPDATE").AsNoTracking().SingleOrDefaultAsync(cancellationToken);

    private static (string Value, DateTimeOffset ExpiresAt) Issue(
        JanusDbContext db, Terminal terminal, string kind, IConfiguration configuration, string actor, DateTimeOffset now, IssuedCertificate? certificate)
    {
        var token = TerminalToken.Generate();
        var expiresAt = now.AddDays(TerminalTokenLifetime.ResolveDays(configuration["Terminals:TokenLifetimeDays"]));
        db.EquipmentCredentials.Add(new EquipmentCredential
        {
            OrganizationId = terminal.OrganizationId,
            TerminalId = terminal.Id,
            Kind = kind,
            TokenHash = TerminalToken.ComputeHash(token),
            ExpiresAt = expiresAt,
            CertificateThumbprint = certificate?.Thumbprint,
            CertificateSerial = certificate?.SerialNumber,
            CertificateExpiresAt = certificate?.NotAfter,
            IssuedAt = now,
            IssuedBy = actor
        });
        return (token, expiresAt);
    }

    private static void Audit(JanusDbContext db, Terminal terminal, string action, DateTimeOffset tokenExpiresAt, string actor, string? reason, DateTimeOffset now) =>
        db.TerminalAuditLogs.Add(new TerminalAuditLog
        {
            OrganizationId = terminal.OrganizationId,
            TerminalId = terminal.Id,
            TerminalCode = terminal.Code,
            Action = action,
            Reason = reason,
            TokenExpiresAt = tokenExpiresAt,
            Actor = actor,
            CreatedAt = now
        });

    // Un secret n'apparaît que dans cette réponse : aucun intermédiaire ne doit la garder.
    private static void NoStore(HttpContext http)
    {
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers.Pragma = "no-cache";
    }
}
