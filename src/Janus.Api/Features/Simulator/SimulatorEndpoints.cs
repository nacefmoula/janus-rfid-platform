using System.Security.Claims;
using Janus.Api.Common;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Simulator;

/// <summary>Lecture minimale des cartes pour les terminaux et le simulateur (jamais de solde).</summary>
public static class SimulatorEndpoints
{
    /// <summary>Enregistre les routes de la fonctionnalité.</summary>
    public static IEndpointRouteBuilder MapSimulatorEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // REV-02 / FIN-02: Endpoint dédié au simulateur ne retournant que les informations minimales (sans solde financier ni métadonnées internes), avec limite paginée
        endpoints.MapGet("/api/simulator/cards", async (HttpRequest http, ClaimsPrincipal user, JanusDbContext db) =>
        {
            var (limit, offset) = OffsetRequest.FromQuery(http.Query, defaultLimit: 20, maxLimit: 50);

            return Results.Ok(await db.Cards.AsNoTracking().VisibleTo(user)
                .OrderBy(c => c.Uid)
                .Skip(offset)
                .Take(limit)
                .Select(c => new
                {
                    c.Uid,
                    status = c.Status.ToString(),
                    c.Label
                }).ToListAsync());
        })
            .RequireAuthorization(JanusPolicies.CardsRead)
            .RequireRateLimiting(JanusRateLimitPolicies.CardsRead);

        // JANUS-SEC-002: Endpoint minimal de vérification de présence pour le simulateur et les valideurs (masque le solde et les transactions)
        endpoints.MapGet("/api/simulator/cards/{uid}/presence", async (string uid, ClaimsPrincipal user, JanusDbContext db) =>
        {
            if (string.IsNullOrWhiteSpace(uid) || uid.Length > 64)
                return Results.BadRequest(new { error = "invalid_uid", message = "Valid card UID is required." });

            var normalized = uid.Trim().ToUpperInvariant();
            var card = await db.Cards.AsNoTracking().VisibleTo(user).SingleOrDefaultAsync(c => c.Uid == normalized);
            if (card is null) return Results.NotFound(new { error = "card_not_found" });

            return Results.Ok(new
            {
                uid = card.Uid,
                status = card.Status.ToString()
            });
        })
            .RequireAuthorization(JanusPolicies.CardsRead)
            .RequireRateLimiting(JanusRateLimitPolicies.CardsRead);

        return endpoints;
    }
}
