using System.Globalization;
using System.Security.Claims;
using Janus.Api.Features.EdgeSync;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.EdgeSync;
using Janus.Domain.Network;
using Janus.Domain.Passes;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Passes;

/// <summary>Titres numériques présentés à une borne.</summary>
/// <param name="Events">Réponses de la borne, 100 au plus.</param>
public sealed record PassPassagesRequest(IReadOnlyList<PassPassageEvent?>? Events);

/// <summary>Titre numérique présenté à une borne. Le texte du code n'est jamais envoyé.</summary>
/// <param name="EventId">Clé d'idempotence générée par la borne.</param>
/// <param name="OccurredAt">Heure de la borne.</param>
/// <param name="PassId">Titre authentique ; null si le code était illisible ou fabriqué.</param>
/// <param name="CredentialCode">Support authentique.</param>
/// <param name="Accepted">Feu vert.</param>
/// <param name="Reason">Réponse de la borne.</param>
/// <param name="LineId">Ligne.</param>
/// <param name="SectionId">Section de montée.</param>
/// <param name="SectionSource">GPS, DRIVER ou LINE_DEFAULT.</param>
/// <param name="ListVersion">Version des listes de la borne.</param>
/// <param name="ListsStale">Les listes avaient plus de 24 heures.</param>
public sealed record PassPassageEvent(
    Guid EventId, DateTimeOffset OccurredAt, long? PassId, string? CredentialCode, bool Accepted, string? Reason, string? LineId, string? SectionId, string? SectionSource,
    long ListVersion, bool ListsStale);

/// <summary>Réponse pour un événement.</summary>
/// <param name="EventId">Événement.</param>
/// <param name="Result">RECORDED, DUPLICATE, ANOMALY, CONFLICT ou INVALID.</param>
/// <param name="Reason">Champ refusé, ou remarque.</param>
public sealed record PassPassageResult(Guid EventId, string Result, string? Reason);

/// <summary>Réponses, dans l'ordre de la demande.</summary>
public sealed record PassPassagesResponse(IReadOnlyList<PassPassageResult> Results);

/// <summary>
/// Réception des titres numériques présentés aux bornes (ADR-022). La plateforme ne refait pas la décision : le feu s'est déjà allumé.
/// Elle note, compte, et marque ce qui ne va pas. Chaque événement a sa réponse : un mauvais ne retient pas les autres.
/// </summary>
public static class PassPassageEndpoints
{
    /// <summary>Taille maximale d'un envoi.</summary>
    private const int MaxEvents = 100;
    private static readonly TimeSpan ClockTolerance = TimeSpan.FromMinutes(5);
    // Une borne dont l'horloge est repartie de zéro ne date rien d'utile.
    private static readonly DateTimeOffset Earliest = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Furthest = TimeSpan.FromDays(366);

    /// <summary>Enregistre la route.</summary>
    public static IEndpointRouteBuilder MapPassPassageEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // Comme les lots de cartes : le coût est le nombre d'événements (EdgeEventRateLimiter), pas le nombre de demandes.
        endpoints.MapPost("/api/terminals/me/pass-passages", ReceiveAsync).RequireAuthorization(JanusPolicies.TerminalOnly);
        return endpoints;
    }

    private static async Task<IResult> ReceiveAsync(
        PassPassagesRequest? request, HttpContext http, ClaimsPrincipal user, JanusDbContext db, EdgeEventRateLimiter limiter, ServiceDayClock clock, TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        // La borne est celle du jeton, jamais du corps.
        var terminalId = user.Identity?.Name ?? user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (terminalId is null || JanusClaims.GetOrganizationId(user) is not { } organizationId)
            return Results.Json(new { error = "unauthorized", message = "Terminal identity is incomplete." }, statusCode: StatusCodes.Status401Unauthorized);
        if (request?.Events is not { Count: > 0 and <= MaxEvents } events || events.Any(e => e is null))
            return Results.BadRequest(new { error = "invalid_batch", message = $"A list of 1 to {MaxEvents} events is required." });
        if (!limiter.TryAcquire(terminalId, events.Count, out var retryAfter))
        {
            http.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
            return Results.Json(new { error = "rate_limited", message = "Too many events for this terminal. Retry later." }, statusCode: StatusCodes.Status429TooManyRequests);
        }

        var received = timeProvider.GetUtcNow();
        var codes = events.Select(e => e!.CredentialCode).Where(c => c is { Length: PassTicketFormat.CredentialCodeLength }).Distinct().ToList();
        var known = await db.PassCredentials.AsNoTracking().Where(c => c.OrganizationId == organizationId && codes.Contains(c.Code))
            .ToDictionaryAsync(c => c.Code, StringComparer.Ordinal, cancellationToken);
        var results = new List<PassPassageResult>(events.Count);
        foreach (var e in events)
            results.Add(await RecordAsync(db, terminalId, organizationId, e!, known, clock, received));
        return Results.Ok(new PassPassagesResponse(results));
    }

    private static async Task<PassPassageResult> RecordAsync(
        JanusDbContext db, string terminalId, int organizationId, PassPassageEvent e, Dictionary<string, PassCredential> known, ServiceDayClock clock, DateTimeOffset received)
    {
        if (InvalidField(e, received) is { } field)
            return new(e.EventId, EdgeEventResults.Invalid, field);
        var occurredAt = e.OccurredAt.ToUniversalTime();
        var credential = e.CredentialCode is { } code && known.TryGetValue(code, out var found) && found.PassId == e.PassId ? found : null;
        var flag = e.PassId is not null && credential is null ? PassPassageFlags.UnknownPass
            : e.Accepted && credential?.RevokedAt <= occurredAt ? PassPassageFlags.BlockedPass
            : occurredAt - received > ClockTolerance ? PassPassageFlags.ClockSkew
            : null;
        var (passage, created) = await db.InsertOrFindAsync(new PassPassage
        {
            OrganizationId = organizationId, TerminalId = terminalId, EventId = e.EventId, PassId = credential?.PassId, CredentialCode = e.CredentialCode,
            Accepted = e.Accepted, Reason = e.Reason!, LineCode = e.LineId!, SectionCode = e.SectionId!, SectionSource = e.SectionSource!, ListVersion = e.ListVersion,
            ListsStale = e.ListsStale, OccurredAt = occurredAt, ServiceDay = clock.ServiceDayOf(occurredAt), ReceivedAt = received, Flag = flag
        }, () => db.PassPassages.AsNoTracking().SingleOrDefaultAsync(p => p.TerminalId == terminalId && p.EventId == e.EventId, CancellationToken.None));
        db.ChangeTracker.Clear();
        if (created)
            return new(e.EventId, flag is null ? EdgeEventResults.Recorded : EdgeEventResults.Anomaly, flag);
        // La base garde les microsecondes : l'heure est comparée à la milliseconde près.
        var same = passage.Reason == e.Reason && passage.CredentialCode == e.CredentialCode && passage.LineCode == e.LineId && passage.SectionCode == e.SectionId
            && (passage.OccurredAt - occurredAt).Duration() < TimeSpan.FromMilliseconds(1);
        return new(e.EventId, same ? EdgeEventResults.Duplicate : EdgeEventResults.Conflict, same ? passage.Flag : null);
    }

    // Premier champ hors du contrat, ou null.
    private static string? InvalidField(PassPassageEvent e, DateTimeOffset received) =>
        e.EventId == Guid.Empty ? "eventId"
        : e.OccurredAt < Earliest || e.OccurredAt > received + Furthest ? "occurredAt"
        : e.Reason is null || !PassPassageReasons.All.Contains(e.Reason) ? "reason"
        : e.Accepted != (e.Reason == PassReasons.Valid) || (e.Accepted && e.PassId is null) ? "accepted"
        : e.PassId is null != (e.CredentialCode is null) || e.CredentialCode is { Length: not PassTicketFormat.CredentialCodeLength } ? "credentialCode"
        : e.CredentialCode?.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')) == true ? "credentialCode"
        : !NetworkCodes.IsValid(e.LineId) ? "lineId"
        : !NetworkCodes.IsValid(e.SectionId) ? "sectionId"
        : !EdgeContractCodes.TryParseSectionSource(e.SectionSource, out _) ? "sectionSource"
        : null;
}
