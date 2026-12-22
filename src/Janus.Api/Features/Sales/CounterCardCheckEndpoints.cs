using System.Security.Claims;
using Janus.Api.Features.Cards;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Cards;
using Janus.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Sales;

/// <summary>Demande d'état d'une carte par un guichet : l'UID est dans le corps, jamais dans l'URL (journaux d'accès).</summary>
/// <param name="CardUid">Carte présentée au guichet.</param>
public sealed record CounterCardCheckRequest(string? CardUid);

/// <summary>État d'une carte vu par un guichet.</summary>
/// <param name="CardUid">UID normalisé.</param>
/// <param name="State">État maintenant (<see cref="CardBlockStates"/>).</param>
/// <param name="ReplacementOf">Carte perdue ou volée que cette carte remplace, d'après son émission reçue ; sinon null (guichet guidé 1b-2).</param>
public sealed record CounterCardCheckResponse(string CardUid, string State, string? ReplacementOf);

/// <summary>
/// État d'une carte lu par un guichet en ligne avant une vente (guichet guidé 1b-1) : utilisable, en opposition, déclarée
/// perdue ou volée. Seulement pour une carte de son organisation : toute autre carte (inconnue, d'une autre organisation)
/// répond 404, sans révéler son existence. Aucune donnée de porteur ni aucun montant.
/// </summary>
public static class CounterCardCheckEndpoints
{
    /// <summary>Permission du jeton de guichet pour lire l'état d'une carte.</summary>
    public const string Permission = "card-check:read";

    /// <summary>Enregistre la route.</summary>
    public static IEndpointRouteBuilder MapCounterCardCheckEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/counters/me/card-checks", CheckAsync)
            .RequireAuthorization(JanusPolicies.CounterOnly)
            .RequireRateLimiting(JanusRateLimitPolicies.CardsRead);
        return endpoints;
    }

    private static async Task<IResult> CheckAsync(
        CounterCardCheckRequest? request,
        ClaimsPrincipal user,
        JanusDbContext db,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        // L'organisation vient uniquement du jeton du guichet.
        if (!user.HasClaim("permission", Permission) || JanusClaims.GetOrganizationId(user) is not int organizationId)
            return Results.Json(new { error = "forbidden" }, statusCode: StatusCodes.Status403Forbidden);
        var uid = CardLossEndpoints.NormalizeUid(request?.CardUid);
        if (uid is null || !SaleJournalFormat.IsValidCardUid(uid))
            return Results.BadRequest(new { error = "invalid_card_uid", message = "cardUid is required." });
        var cardId = await db.Cards.AsNoTracking()
            .Where(c => c.Uid == uid && c.OrganizationId == organizationId)
            .Select(c => (int?)c.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (cardId is not { } id)
            return Results.NotFound(new { error = "card_not_found", message = "No card of this organization has this UID." });
        var state = await SaleBatchEndpoints.CardStateAtAsync(db, organizationId, id, uid, timeProvider.GetUtcNow());
        var replacementOf = await db.Sales.AsNoTracking()
            .Where(s => s.CardId == id && s.OrganizationId == organizationId && s.Type == SaleTypes.CardIssue && s.ReplacedCardUid != null)
            .OrderBy(s => s.Id)
            .Select(s => s.ReplacedCardUid)
            .FirstOrDefaultAsync(cancellationToken);
        return Results.Ok(new CounterCardCheckResponse(uid, state, replacementOf));
    }
}
