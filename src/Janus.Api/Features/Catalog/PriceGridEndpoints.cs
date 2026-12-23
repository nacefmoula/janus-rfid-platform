using System.Globalization;
using System.Security.Claims;
using Janus.Api.Features.Network;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain.Catalog;
using Janus.Domain.Network;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Catalog;

/// <summary>
/// Grilles de prix d'une organisation (lot 7.1b, ADR-010 §2.2 et §2.7) : publiées en une fois, versionnées, au plus tôt
/// le lendemain, jamais modifiées. Administrateur uniquement.
/// </summary>
public static class PriceGridEndpoints
{
    /// <summary>Enregistre les routes de la fonctionnalité.</summary>
    public static IEndpointRouteBuilder MapPriceGridEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/organizations/{organizationCode}/price-grids", PublishAsync)
            .RequireAuthorization(AccountPermissions.ReferentialManage)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);

        endpoints.MapGet("/api/organizations/{organizationCode}/price-grids", InEffectAsync)
            .RequireAuthorization(AccountPermissions.ReferentialRead)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);

        endpoints.MapGet("/api/organizations/{organizationCode}/price-grids/{version}", GetAsync)
            .RequireAuthorization(AccountPermissions.ReferentialRead)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);

        return endpoints;
    }

    private static async Task<IResult> PublishAsync(
        string organizationCode,
        PriceGridRequest request,
        ClaimsPrincipal user,
        JanusDbContext db,
        IConfiguration configuration,
        TimeProvider timeProvider,
        ServiceDayClock clock,
        CancellationToken cancellationToken)
    {
        if (request.BaseVersion is not { } baseVersion || baseVersion < 0)
            return Results.BadRequest(new { error = "invalid_base_version", message = "baseVersion (the latest grid known to the client, 0 if none) is required." });
        var reason = ReferentialTransaction.NormalizeReason(request.Reason);
        if (reason is null)
            return ReferentialTransaction.InvalidReason();
        var actor = ReferentialTransaction.ActorOf(user);
        var now = timeProvider.GetUtcNow();
        var drafts = request.Prices?.Select(p => new PriceDraft(p?.ProductCode, p?.ProfileCode, p?.PriceMillimes)).ToList();

        return await ReferentialTransaction.RunAsync(db, configuration, organizationCode, async organization =>
        {
            var products = await db.Products.AsNoTracking().Where(p => p.OrganizationId == organization.Id)
                .ToDictionaryAsync(p => p.Code, p => p.Id, StringComparer.Ordinal, cancellationToken);
            var profiles = await ProfilesOnAsync(db, organization.Id, request.EffectiveFrom ?? DateOnly.MinValue, cancellationToken);
            var (grid, refusal) = PriceGridRules.Validate(request.EffectiveFrom, request.NewCardFeeMillimes, drafts, clock.ServiceDayOf(now), products, profiles);
            if (refusal is not null)
                return ReferentialTransaction.Refused(refusal);

            var latest = await db.PriceGrids.Where(g => g.OrganizationId == organization.Id).MaxAsync(g => (int?)g.Version, cancellationToken) ?? 0;
            if (latest != baseVersion)
                return StaleVersion(latest);

            var entity = new PriceGrid
            {
                OrganizationId = organization.Id,
                Version = latest + 1,
                EffectiveFrom = grid!.EffectiveFrom,
                NewCardFeeMillimes = grid.NewCardFeeMillimes,
                Reason = reason,
                CreatedBy = actor,
                CreatedAt = now
            };
            foreach (var (productId, profileId, price) in grid.Prices)
                entity.Entries.Add(new PriceGridEntry { OrganizationId = organization.Id, ProductId = productId, ProfileId = profileId, PriceMillimes = price });
            db.PriceGrids.Add(entity);
            await db.SaveChangesAsync(cancellationToken);
            return Results.Created(string.Create(CultureInfo.InvariantCulture, $"/api/organizations/{organization.Code}/price-grids/{entity.Version}"),
                await ToDtoAsync(db, entity, organization.Code, cancellationToken));
        }, cancellationToken, uniqueViolation: constraint => constraint == "IX_PriceGrids_OrganizationId_Version" ? StaleVersion(null) : null);
    }

    private static async Task<IResult> InEffectAsync(
        string organizationCode,
        string? day,
        JanusDbContext db,
        TimeProvider timeProvider,
        ServiceDayClock clock,
        CancellationToken cancellationToken)
    {
        DateOnly serviceDay;
        if (day is null)
            serviceDay = clock.ServiceDayOf(timeProvider.GetUtcNow());
        else if (!ReferentialTransaction.TryParseDay(day, out serviceDay))
            return Results.BadRequest(new { error = "invalid_day", message = "day must be a service day yyyy-MM-dd." });

        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        var grids = await db.PriceGrids.AsNoTracking().Where(g => g.OrganizationId == organization.Id && g.EffectiveFrom <= serviceDay).ToListAsync(cancellationToken);
        var inEffect = VersionSchedule.InEffect(grids, serviceDay);
        if (inEffect is null)
            return Results.NotFound(new { error = "price_grid_not_found", message = "No price grid is in effect on this service day." });
        var grid = await db.PriceGrids.AsNoTracking().Include(g => g.Entries).SingleAsync(g => g.Id == inEffect.Id, cancellationToken);
        return Results.Ok(await ToDtoAsync(db, grid, organization.Code, cancellationToken));
    }

    private static async Task<IResult> GetAsync(string organizationCode, int version, JanusDbContext db, CancellationToken cancellationToken)
    {
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        var grid = await db.PriceGrids.AsNoTracking().Include(g => g.Entries)
            .SingleOrDefaultAsync(g => g.OrganizationId == organization.Id && g.Version == version, cancellationToken);
        return grid is null
            ? Results.NotFound(new { error = "price_grid_not_found" })
            : Results.Ok(await ToDtoAsync(db, grid, organization.Code, cancellationToken));
    }

    /// <summary>Profils de l'organisation avec le statut de leur version en vigueur à <paramref name="day"/>.</summary>
    private static async Task<Dictionary<string, GridProfile>> ProfilesOnAsync(JanusDbContext db, int organizationId, DateOnly day, CancellationToken cancellationToken)
    {
        var profiles = await db.Profiles.AsNoTracking().Where(p => p.OrganizationId == organizationId).ToListAsync(cancellationToken);
        var versions = await db.ProfileVersions.AsNoTracking()
            .Where(v => v.OrganizationId == organizationId && v.EffectiveFrom <= day)
            .ToListAsync(cancellationToken);
        var statuses = versions.GroupBy(v => v.ProfileId).ToDictionary(g => g.Key, g => VersionSchedule.InEffect(g, day)!.Status);
        return profiles.ToDictionary(p => p.Code, p => new GridProfile(p.Id, p.Nature, statuses.GetValueOrDefault(p.Id)), StringComparer.Ordinal);
    }

    private static async Task<PriceGridDto> ToDtoAsync(JanusDbContext db, PriceGrid grid, string organizationCode, CancellationToken cancellationToken)
    {
        var products = await db.Products.AsNoTracking().Where(p => p.OrganizationId == grid.OrganizationId).ToDictionaryAsync(p => p.Id, p => p.Code, cancellationToken);
        var profiles = await db.Profiles.AsNoTracking().Where(p => p.OrganizationId == grid.OrganizationId).ToDictionaryAsync(p => p.Id, p => p.Code, cancellationToken);
        var prices = grid.Entries
            .Select(e => new PriceDto(products[e.ProductId], profiles[e.ProfileId], e.PriceMillimes))
            .OrderBy(p => p.ProductCode, StringComparer.Ordinal)
            .ThenBy(p => p.ProfileCode, StringComparer.Ordinal)
            .ToList();
        return new PriceGridDto(organizationCode, grid.Version, grid.EffectiveFrom, grid.NewCardFeeMillimes, prices, grid.Reason, grid.CreatedBy, grid.CreatedAt);
    }

    private static IResult StaleVersion(int? currentVersion) =>
        Results.Conflict(new { error = LineVersionRules.StaleVersion, message = "Another price grid was published since baseVersion: read the grids again.", currentVersion });
}
