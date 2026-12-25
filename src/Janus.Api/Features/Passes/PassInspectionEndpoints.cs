using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Janus.Api.Features.Field;
using Janus.Api.Features.OnlineSales;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain.Field;
using Janus.Domain.OnlineSales;
using Janus.Domain.Passes;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;

namespace Janus.Api.Features.Passes;

/// <summary>De quoi vérifier un titre sans réseau. Rien n'y est secret.</summary>
/// <param name="IssuedAt">Heure de la liste.</param>
/// <param name="OrganizationCode">Société.</param>
/// <param name="Keys">Clés publiques du serveur.</param>
/// <param name="Blocked">Supports bloqués.</param>
/// <param name="Holidays">Jours fériés.</param>
/// <param name="ServiceDayEnd">Heure de fin d'une journée de service, en minutes après minuit.</param>
public sealed record PassMaterialResponse(DateTimeOffset IssuedAt, string OrganizationCode, IReadOnlyList<string> Keys, IReadOnlyList<string> Blocked, IReadOnlyList<DateOnly> Holidays, int ServiceDayEnd);

/// <summary>Contrôle d'un titre numérique.</summary>
/// <param name="RequestId">Clé d'idempotence générée par l'appareil.</param>
/// <param name="Code">Texte du code lu.</param>
/// <param name="LineCode">Ligne du véhicule.</param>
/// <param name="SectionCode">Section de montée.</param>
/// <param name="OccurredAt">Heure du contrôle, s'il part plus tard.</param>
/// <param name="Deferred">Fait sans réseau.</param>
public sealed record PassCheckRequest(Guid RequestId, string? Code, string? LineCode, string? SectionCode, DateTimeOffset? OccurredAt = null, bool Deferred = false);

/// <summary>Réponse d'un contrôle.</summary>
/// <param name="Shared">Le même titre vient d'être contrôlé sur une autre ligne.</param>
/// <param name="HasPhoto">La photo se demande avec le numéro du contrôle.</param>
public sealed record PassCheckResponse(
    long Id, DateTimeOffset CheckedAt, bool Accepted, string Reason, long? PassId, string? DisplayName, int? BirthYear, string? ProfileNature, string? Kind,
    DateOnly? FirstServiceDay, DateOnly? LastServiceDay, bool Shared, bool HasPhoto);

/// <summary>Contrôle à bord des titres numériques (ADR-017 §2.2). Le serveur refait la décision du téléphone, à l'heure du contrôle.</summary>
public static class PassInspectionEndpoints
{
    /// <summary>Deux contrôles du même titre sur deux lignes dans ce délai : quelqu'un partage son écran.</summary>
    private static readonly TimeSpan SharedWithin = TimeSpan.FromMinutes(10);
    /// <summary>La photo ne se regarde qu'au moment du contrôle : un contrôleur ne feuillette pas les visages.</summary>
    private static readonly TimeSpan PhotoFor = TimeSpan.FromMinutes(5);

    /// <summary>Enregistre les routes.</summary>
    public static IEndpointRouteBuilder MapPassInspectionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/inspection").RequireAuthorization(AccountPermissions.FieldOperate).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        group.MapGet("/pass-material", MaterialAsync);
        group.MapPost("/pass-checks", CheckAsync);
        group.MapGet("/pass-checks/{checkId:long}/photo", PhotoAsync);
        return endpoints;
    }

    private static async Task<IResult> MaterialAsync(HttpContext http, ClaimsPrincipal user, PassIssuer issuer, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (JanusClaims.GetOrganizationId(user) is not { } organizationId)
            return Forbidden();
        var now = timeProvider.GetUtcNow();
        var material = await issuer.MaterialAsync(organizationId, now, cancellationToken);
        var response = new PassMaterialResponse(now, material.OrganizationCode, material.ServerKeys, [.. material.BlockedCodes.Order(StringComparer.Ordinal)], material.Holidays.Holidays, (int)material.Clock.EndTime.TotalMinutes);
        var content = string.Join('\n', [response.OrganizationCode, .. response.Keys, .. response.Blocked, .. response.Holidays.Select(h => h.ToString("O")), response.ServiceDayEnd.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        var tag = $"\"{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)))}\"";
        http.Response.Headers.ETag = tag;
        http.Response.Headers.CacheControl = "private, no-cache";
        return http.Request.GetTypedHeaders().IfNoneMatch.Any(known => known.Compare(new EntityTagHeaderValue(tag), useStrongComparison: false))
            ? Results.StatusCode(StatusCodes.Status304NotModified)
            : Results.Ok(response);
    }

    private static async Task<IResult> CheckAsync(
        PassCheckRequest? request, ClaimsPrincipal user, JanusDbContext db, PassIssuer issuer, TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        if (JanusClaims.GetOrganizationId(user) is not { } organizationId || JanusClaims.GetAccountId(user) is not { } accountId)
            return Forbidden();
        if (request is null || request.RequestId == Guid.Empty)
            return Results.BadRequest(new { error = "invalid_request_id", message = "A client-generated requestId (UUID) is required." });
        if (string.IsNullOrWhiteSpace(request.Code))
            return Results.BadRequest(new { error = "invalid_code", message = "code is required." });
        var received = timeProvider.GetUtcNow();
        if (FieldTime.Resolve(request.OccurredAt, received) is not { } now)
            return InspectionEndpoints.InvalidTime();
        var today = clock.ServiceDayOf(now);
        var (place, placeError) = await InspectionEndpoints.FindPlaceAsync(db, organizationId, request.LineCode, request.SectionCode, today, cancellationToken);
        if (placeError is not null)
            return placeError;
        var (line, section) = place!.Value;

        var result = PassInspection.Decide(request.Code, await issuer.MaterialAsync(organizationId, now, cancellationToken), line, section, now);
        // Un titre bien signé dont la ligne n'est plus en base ne devrait pas exister : il ne passe pas pour valable.
        var passId = result.Ticket is { } ticket && await db.DigitalPasses.AnyAsync(p => p.Id == ticket.PassId && p.OrganizationId == organizationId, cancellationToken) ? ticket.PassId : (long?)null;
        if (result.Accepted && passId is null)
            result = new PassInspectionResult(PassReasons.Forged, null);
        var (from, to) = (now - SharedWithin, now + SharedWithin);
        var shared = passId is not null && await db.PassChecks.AnyAsync(c => c.PassId == passId && c.LineCode != line && c.CheckedAt >= from && c.CheckedAt <= to, cancellationToken);
        var (check, created) = await db.InsertOrFindAsync(new PassCheck
        {
            OrganizationId = organizationId, AccountId = accountId, RequestId = request.RequestId, PassId = passId, CredentialCode = passId is null ? null : result.Ticket!.CredentialCode,
            LineCode = line, SectionCode = section, CheckedAt = now, ReceivedAt = request.Deferred || now != received ? received : null, ServiceDay = today, Reason = result.Reason, Shared = shared
        }, () => db.PassChecks.AsNoTracking().SingleOrDefaultAsync(c => c.AccountId == accountId && c.RequestId == request.RequestId, CancellationToken.None));
        if (!created && (check.PassId != passId || check.LineCode != line || check.SectionCode != section))
            return Results.Conflict(new { error = "request_id_conflict", message = "This requestId was already used with different content." });
        var hasPhoto = passId is not null && await PhotoOf(db, passId.Value).AnyAsync(cancellationToken);
        return Results.Ok(new PassCheckResponse(check.Id, check.CheckedAt, check.Reason == PassReasons.Valid, check.Reason, check.PassId, result.Ticket?.DisplayName, result.Ticket?.BirthYear,
            result.Ticket?.ProfileNature, result.Ticket?.Kind, result.Ticket?.FirstServiceDay, result.Ticket?.LastServiceDay, check.Shared, hasPhoto));
    }

    private static async Task<IResult> PhotoAsync(long checkId, HttpContext http, ClaimsPrincipal user, JanusDbContext db, FileProtector protector, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var accountId = JanusClaims.GetAccountId(user);
        var since = timeProvider.GetUtcNow() - PhotoFor;
        var passId = await db.PassChecks.AsNoTracking().Where(c => c.Id == checkId && c.AccountId == accountId && (c.ReceivedAt ?? c.CheckedAt) >= since).Select(c => c.PassId).SingleOrDefaultAsync(cancellationToken);
        var photo = passId is { } known ? await PhotoOf(db, known).OrderByDescending(f => f.Id).FirstOrDefaultAsync(cancellationToken) : null;
        return TravellerApplicationEndpoints.Image(http, protector, photo);
    }

    private static IQueryable<ApplicationFile> PhotoOf(JanusDbContext db, long passId) =>
        db.ApplicationFiles.AsNoTracking().Where(f => f.Kind == ApplicationFileKinds.Photo && f.Content != null && db.DigitalPasses.Any(p => p.Id == passId && p.ApplicationId == f.ApplicationId));

    private static IResult Forbidden() => Results.Json(new { error = "inspector_account_required", message = "This page needs an inspector account." }, statusCode: StatusCodes.Status403Forbidden);
}
