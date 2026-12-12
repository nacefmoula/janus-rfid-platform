using System.Security.Claims;
using Janus.Api.Features.Cards;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Sales;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Sales;

/// <summary>Demande de plan d'un guichet : l'UID est dans le corps, jamais dans l'URL (journaux d'accès).</summary>
/// <param name="CardUid">Carte perdue ou volée.</param>
public sealed record CounterReplacementPlanRequest(string? CardUid);

/// <summary>
/// Plan de reconstitution lu par un guichet (lot 7.2b-2, décision H11, extension de G14 validée par le propriétaire) :
/// seulement pour une carte déjà déclarée perdue ou volée de son organisation. Toute autre carte (inconnue, d'une autre
/// organisation ou non déclarée) répond 404, sans révéler son existence. Aucune donnée de porteur.
/// </summary>
public static class CounterReplacementPlanEndpoints
{
    /// <summary>Permission du jeton de guichet pour lire un plan.</summary>
    public const string Permission = "replacement-plan:read";

    /// <summary>Enregistre la route.</summary>
    public static IEndpointRouteBuilder MapCounterReplacementPlanEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/counters/me/replacement-plans", PlanAsync)
            .RequireAuthorization(JanusPolicies.CounterOnly)
            .RequireRateLimiting(JanusRateLimitPolicies.CardsRead);
        return endpoints;
    }

    private static async Task<IResult> PlanAsync(
        CounterReplacementPlanRequest? request,
        ClaimsPrincipal user,
        JanusDbContext db,
        ServiceDayClock clock,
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
        var plan = cardId is not { } id ? null
            : await ReplacementPlans.LoadAsync(db, organizationId, id, clock.ServiceDayOf(timeProvider.GetUtcNow()), cancellationToken);
        return plan is null
            ? Results.NotFound(new { error = "replacement_plan_not_found", message = "No card of this organization is declared lost or stolen under this UID." })
            : Results.Ok(plan);
    }
}
