using System.Security.Claims;
using Janus.Api.Features.Network;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain.Catalog;
using Janus.Domain.Network;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Catalog;

/// <summary>
/// Produits d'une organisation (lot 7.1b, ADR-010 §2.2) : durée, variante et périmètre, jamais modifiés. Le périmètre est
/// vérifié contre la dernière version publiée de chaque ligne. Administrateur uniquement.
/// </summary>
public static class ProductEndpoints
{
    /// <summary>Enregistre les routes de la fonctionnalité.</summary>
    public static IEndpointRouteBuilder MapProductEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/organizations/{organizationCode}/products", CreateAsync)
            .RequireAuthorization(AccountPermissions.ReferentialManage)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);

        endpoints.MapGet("/api/organizations/{organizationCode}/products", ListAsync)
            .RequireAuthorization(AccountPermissions.ReferentialRead)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);

        endpoints.MapGet("/api/organizations/{organizationCode}/products/{productCode}", GetAsync)
            .RequireAuthorization(AccountPermissions.ReferentialRead)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);

        return endpoints;
    }

    private static async Task<IResult> CreateAsync(
        string organizationCode,
        ProductCreateRequest request,
        ClaimsPrincipal user,
        JanusDbContext db,
        IConfiguration configuration,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var reason = ReferentialTransaction.NormalizeReason(request.Reason);
        if (reason is null)
            return ReferentialTransaction.InvalidReason();
        var actor = ReferentialTransaction.ActorOf(user);
        var lines = request.Lines?.Select(l => new PerimeterLineDraft(l?.LineCode, l?.SectionCodes)).ToList();

        return await ReferentialTransaction.RunAsync(db, configuration, organizationCode, async organization =>
        {
            var latest = await LatestLineVersionsAsync(db, organization.Id, cancellationToken);
            var (product, refusal) = ProductRules.Validate(request.Code, request.Name, request.DurationDays, request.Variant,
                request.WholeNetwork ?? false, lines, latest);
            if (refusal is not null)
                return ReferentialTransaction.Refused(refusal);
            if (await db.Products.AnyAsync(p => p.OrganizationId == organization.Id && p.Code == product!.Code, cancellationToken))
                return CodeTaken();

            var entity = new Product
            {
                OrganizationId = organization.Id,
                Code = product!.Code,
                Name = product.Name,
                DurationDays = product.DurationDays,
                Variant = product.Variant,
                WholeNetwork = product.WholeNetwork,
                Reason = reason,
                CreatedBy = actor,
                CreatedAt = timeProvider.GetUtcNow()
            };
            foreach (var (lineCode, sectionCode) in product.Sections)
                entity.Sections.Add(new ProductSection { OrganizationId = organization.Id, LineCode = lineCode, SectionCode = sectionCode });
            db.Products.Add(entity);
            await db.SaveChangesAsync(cancellationToken);
            return Results.Created($"/api/organizations/{organization.Code}/products/{entity.Code}", ToDto(entity, organization.Code));
        }, cancellationToken, uniqueViolation: constraint => constraint == "IX_Products_OrganizationId_Code" ? CodeTaken() : null);
    }

    private static async Task<IResult> ListAsync(string organizationCode, JanusDbContext db, CancellationToken cancellationToken)
    {
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        var products = await db.Products.AsNoTracking().Include(p => p.Sections)
            .Where(p => p.OrganizationId == organization.Id)
            .OrderBy(p => p.Code)
            .ToListAsync(cancellationToken);
        return Results.Ok(products.Select(p => ToDto(p, organization.Code)).ToList());
    }

    private static async Task<IResult> GetAsync(string organizationCode, string productCode, JanusDbContext db, CancellationToken cancellationToken)
    {
        var code = NetworkCodes.Normalize(productCode);
        if (!NetworkCodes.IsValid(code))
            return Results.BadRequest(new { error = "invalid_product_code", message = "Invalid product code." });
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        var product = await db.Products.AsNoTracking().Include(p => p.Sections)
            .SingleOrDefaultAsync(p => p.OrganizationId == organization.Id && p.Code == code, cancellationToken);
        return product is null ? Results.NotFound(new { error = "product_not_found" }) : Results.Ok(ToDto(product, organization.Code));
    }

    /// <summary>Dernière version publiée de chaque ligne de l'organisation (sections comprises), par code de ligne.</summary>
    private static async Task<Dictionary<string, NetworkLineVersion>> LatestLineVersionsAsync(JanusDbContext db, int organizationId, CancellationToken cancellationToken)
    {
        var lines = await db.NetworkLines.AsNoTracking().Where(l => l.OrganizationId == organizationId).ToDictionaryAsync(l => l.Id, l => l.Code, cancellationToken);
        var latestIds = await db.NetworkLineVersions.AsNoTracking()
            .Where(v => v.OrganizationId == organizationId)
            .GroupBy(v => v.LineId)
            .Select(g => g.OrderByDescending(v => v.Version).Select(v => v.Id).First())
            .ToListAsync(cancellationToken);
        var versions = await db.NetworkLineVersions.AsNoTracking().Include(v => v.Sections)
            .Where(v => latestIds.Contains(v.Id))
            .ToListAsync(cancellationToken);
        return versions.ToDictionary(v => lines[v.LineId], StringComparer.Ordinal);
    }

    private static ProductDto ToDto(Product p, string organizationCode)
    {
        var lines = p.Sections
            .GroupBy(s => s.LineCode, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new PerimeterLineDto(g.Key, g.Select(s => s.SectionCode).Order(StringComparer.Ordinal).ToList()))
            .ToList();
        return new ProductDto(p.Code, organizationCode, p.Name, p.DurationDays, p.Variant, p.WholeNetwork, lines, p.Reason, p.CreatedBy, p.CreatedAt);
    }

    private static IResult CodeTaken() =>
        Results.Conflict(new { error = "product_code_taken", message = "A product with this code already exists in the organization; product codes are never reused." });
}
