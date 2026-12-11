using System.Security.Claims;
using Janus.Api.Features.Network;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Catalog;
using Janus.Domain.Network;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Sales;

/// <summary>
/// Catalogue en vigueur vu par un guichet (lot 7.2a, décision G14) : profils, produits, grille et frais de nouvelle carte de
/// sa propre organisation, à une journée de service. C'est tout ce qu'il faut pour vendre hors réseau ; aucune donnée
/// personnelle, aucune vente, aucune recette.
/// </summary>
public static class CounterCatalogEndpoints
{
    /// <summary>Enregistre la route.</summary>
    public static IEndpointRouteBuilder MapCounterCatalogEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/counters/me/catalog", CatalogAsync)
            .RequireAuthorization(JanusPolicies.CounterOnly)
            .RequireRateLimiting(JanusRateLimitPolicies.CardsRead);
        return endpoints;
    }

    private static async Task<IResult> CatalogAsync(
        string? day,
        ClaimsPrincipal user,
        JanusDbContext db,
        TimeProvider timeProvider,
        ServiceDayClock clock,
        CancellationToken cancellationToken)
    {
        if (!user.HasClaim("permission", "catalog:read") || JanusClaims.GetOrganizationId(user) is not int organizationId)
            return Results.Json(new { error = "forbidden" }, statusCode: StatusCodes.Status403Forbidden);
        DateOnly serviceDay;
        if (day is null)
            serviceDay = clock.ServiceDayOf(timeProvider.GetUtcNow());
        else if (!ReferentialTransaction.TryParseDay(day, out serviceDay))
            return Results.BadRequest(new { error = "invalid_day", message = "day must be a service day yyyy-MM-dd." });

        var organizationCode = await db.Organizations.AsNoTracking().Where(o => o.Id == organizationId).Select(o => o.Code).SingleAsync(cancellationToken);
        var profiles = await db.Profiles.AsNoTracking().Where(p => p.OrganizationId == organizationId).ToDictionaryAsync(p => p.Id, cancellationToken);
        var versions = await db.ProfileVersions.AsNoTracking()
            .Where(v => v.OrganizationId == organizationId && v.EffectiveFrom <= serviceDay)
            .ToListAsync(cancellationToken);
        var profileDtos = versions
            .GroupBy(v => v.ProfileId)
            .Select(g => VersionSchedule.InEffect(g, serviceDay)!)
            .Select(v => new CounterProfileDto(profiles[v.ProfileId].Code, profiles[v.ProfileId].Nature, v.Name, v.Status,
                v is { EndOfYearMonth: { } month, EndOfYearDay: { } dayOfMonth } ? new EndOfYear(month, dayOfMonth).ToString() : null))
            .OrderBy(p => p.Code, StringComparer.Ordinal)
            .ToList();

        var products = await db.Products.AsNoTracking().Include(p => p.Sections)
            .Where(p => p.OrganizationId == organizationId)
            .ToListAsync(cancellationToken);
        var productDtos = products
            .OrderBy(p => p.Code, StringComparer.Ordinal)
            .Select(p => new CounterProductDto(p.Code, p.Name, p.DurationDays, p.Variant, p.WholeNetwork,
                [.. p.Sections.GroupBy(s => s.LineCode, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal)
                    .Select(g => new CounterPerimeterLineDto(g.Key, [.. g.Select(s => s.SectionCode).Order(StringComparer.Ordinal)]))]))
            .ToList();

        CounterGridDto? gridDto = null;
        var grids = await db.PriceGrids.AsNoTracking().Where(g => g.OrganizationId == organizationId && g.EffectiveFrom <= serviceDay).ToListAsync(cancellationToken);
        if (VersionSchedule.InEffect(grids, serviceDay) is { } inEffect)
        {
            var productCodes = products.ToDictionary(p => p.Id, p => p.Code);
            var entries = await db.PriceGridEntries.AsNoTracking().Where(e => e.PriceGridId == inEffect.Id).ToListAsync(cancellationToken);
            var prices = entries
                .Select(e => new CounterPriceDto(productCodes[e.ProductId], profiles[e.ProfileId].Code, e.PriceMillimes))
                .OrderBy(p => p.ProductCode, StringComparer.Ordinal)
                .ThenBy(p => p.ProfileCode, StringComparer.Ordinal)
                .ToList();
            gridDto = new CounterGridDto(inEffect.Version, inEffect.EffectiveFrom, inEffect.NewCardFeeMillimes, prices);
        }

        return Results.Ok(new CounterCatalogDto(organizationCode, serviceDay, profileDtos, productDtos, gridDto));
    }
}
