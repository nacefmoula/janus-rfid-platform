using System.Security.Claims;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain.Cards;
using Janus.Domain.Validations;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Dashboard;

/// <summary>Synthèse d'exploitation (réservée aux administrateurs), sans montant depuis le lot 7.3b.</summary>
public static class DashboardEndpoints
{
    /// <summary>Enregistre les routes de la fonctionnalité.</summary>
    public static IEndpointRouteBuilder MapDashboardEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // REV-02 : synthèse du tableau de bord (agrégats SQL regroupés). Depuis le lot 7.3b (ADR-010, R3), plus aucun montant :
        // passages acceptés et refusés (lots des bornes et historique) et nombre de cartes par statut.
        endpoints.MapGet("/api/dashboard/summary", async (ClaimsPrincipal user, JanusDbContext db, TimeProvider timeProvider) =>
        {
            var validationCounts = await db.Validations.AsNoTracking().VisibleTo(user)
                .GroupBy(v => v.Decision)
                .Select(g => new { Decision = g.Key, Count = g.Count() })
                .ToListAsync();
            var acceptedValidations = validationCounts.FirstOrDefault(x => x.Decision == ValidationDecision.Accepted)?.Count ?? 0;
            var rejectedValidations = validationCounts.FirstOrDefault(x => x.Decision == ValidationDecision.Rejected)?.Count ?? 0;

            var cardStats = await db.Cards.AsNoTracking().VisibleTo(user)
                .GroupBy(c => c.Status)
                .Select(g => new { Status = g.Key, Count = g.Count() })
                .ToListAsync();
            var activeCardsCount = cardStats.FirstOrDefault(x => x.Status == CardStatus.Active)?.Count ?? 0;
            var revokedCardsCount = cardStats.FirstOrDefault(x => x.Status == CardStatus.Revoked)?.Count ?? 0;

            return Results.Ok(new
            {
                totalValidations = acceptedValidations + rejectedValidations,
                acceptedValidations,
                rejectedValidations,
                activeCardsCount,
                revokedCardsCount,
                totalCardsCount = activeCardsCount + revokedCardsCount,
                scrapedAt = timeProvider.GetUtcNow()
            });
        })
            .RequireAuthorization(AccountPermissions.DashboardRead)
            .RequireRateLimiting(JanusRateLimitPolicies.CardsRead);

        return endpoints;
    }
}
