using System.Globalization;
using System.Security.Claims;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Cards;
using Janus.Domain.EdgeSync;
using Janus.Domain.Network;
using Janus.Domain.Subscriptions;
using Janus.Domain.Terminals;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.EdgeSync;

/// <summary>Listes signées qu'une borne applique hors réseau (ADR-012) : cartes bloquées, équipements révoqués, jours fériés, journée de service.</summary>
public static class EquipmentListsEndpoints
{
    /// <summary>Type du document : JWS compact (RFC 7515).</summary>
    public const string ContentType = "application/jose";

    /// <summary>Enregistre la route.</summary>
    public static IEndpointRouteBuilder MapEquipmentListsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/terminals/me/lists", ListsAsync)
            .RequireAuthorization(JanusPolicies.ListsRead)
            .RequireRateLimiting(JanusRateLimitPolicies.CardsRead);
        return endpoints;
    }

    private static async Task<IResult> ListsAsync(
        ClaimsPrincipal user, HttpContext http, JanusDbContext db, ListSigner signer, ServiceDayClock clock, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (JanusClaims.GetOrganizationId(user) is not { } organizationId)
            return Results.Json(new { error = "forbidden" }, statusCode: StatusCodes.Status403Forbidden);
        var code = await db.Organizations.AsNoTracking().Where(o => o.Id == organizationId).Select(o => o.Code).SingleAsync(cancellationToken);
        // Une déclaration de perte ou de vol révoque la carte dans sa transaction : le statut suffit.
        var cards = await db.Cards.AsNoTracking().Where(c => c.OrganizationId == organizationId && c.Status == CardStatus.Revoked)
            .OrderBy(c => c.Uid).Select(c => c.Uid).ToListAsync(cancellationToken);
        var equipment = await db.Terminals.AsNoTracking().Where(t => t.OrganizationId == organizationId && t.Status == TerminalStatus.Revoked)
            .OrderBy(t => t.Code).Select(t => t.Code).ToListAsync(cancellationToken);
        var holidays = HolidaySchedule.ToCalendar(await db.PublicHolidayEvents.AsNoTracking().Where(e => e.OrganizationId == organizationId).ToListAsync(cancellationToken));

        var now = timeProvider.GetUtcNow().ToUnixTimeSeconds();
        var lists = new EquipmentLists(code, Version: now, IssuedAt: now, cards, equipment,
            [.. holidays.Holidays.Select(day => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))], clock.TimeZone.Id, (int)clock.EndTime.TotalMinutes);
        http.Response.Headers.CacheControl = "no-store";
        return Results.Text(signer.Sign(lists), ContentType);
    }
}
