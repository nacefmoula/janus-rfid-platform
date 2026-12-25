using Janus.Api.Features.Network;
using Janus.Api.Infrastructure.Persistence;
using Janus.Domain.Catalog;
using Janus.Domain.Network;
using Janus.Domain.Passes;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.OnlineSales;

/// <summary>Tarif vendu en ligne.</summary>
internal sealed record OnlineProfile(int Id, string Code, string Nature, string Name, EndOfYear? EndOfYear);

/// <summary>Produit vendu en ligne.</summary>
internal sealed record OnlineProduct(int Id, string Code, string Name, int DurationDays, string Variant, string Perimeter);

/// <summary>
/// Ce qui se vend en ligne une journée donnée : la grille du guichet, sans les produits dont le périmètre est trop long pour un code.
/// </summary>
internal sealed record OnlineCatalog(int GridVersion, IReadOnlyList<OnlineProfile> Profiles, IReadOnlyList<OnlineProduct> Products, IReadOnlyDictionary<(int Product, int Profile), int> Prices)
{
    /// <summary>Prix d'un couple ; null s'il n'est pas vendu.</summary>
    public int? PriceOf(int productId, int profileId) => Prices.TryGetValue((productId, profileId), out var price) ? price : null;

    /// <summary>Lit le catalogue ; null si aucune grille n'est en vigueur.</summary>
    public static async Task<OnlineCatalog?> ReadAsync(JanusDbContext db, int organizationId, DateOnly day, CancellationToken cancellationToken)
    {
        var grids = await db.PriceGrids.AsNoTracking().Where(g => g.OrganizationId == organizationId && g.EffectiveFrom <= day).ToListAsync(cancellationToken);
        if (VersionSchedule.InEffect(grids, day) is not { } grid)
            return null;
        var versions = await db.ProfileVersions.AsNoTracking().Where(v => v.OrganizationId == organizationId && v.EffectiveFrom <= day)
            .Join(db.Profiles, v => v.ProfileId, p => p.Id, (v, p) => new { Profile = p, Version = v }).ToListAsync(cancellationToken);
        var profiles = versions.GroupBy(v => v.Profile.Id)
            .Select(g => (g.First().Profile, Version: VersionSchedule.InEffect(g.Select(x => x.Version), day)!))
            .Where(p => p.Version.Status == ProfileStatuses.Active)
            .Select(p => new OnlineProfile(p.Profile.Id, p.Profile.Code, p.Profile.Nature, p.Version.Name,
                p.Version is { EndOfYearMonth: { } month, EndOfYearDay: { } dayOfMonth } ? new EndOfYear(month, dayOfMonth) : null))
            .OrderBy(p => p.Code, StringComparer.Ordinal).ToList();
        var products = (await db.Products.AsNoTracking().Include(p => p.Sections).Where(p => p.OrganizationId == organizationId).ToListAsync(cancellationToken))
            .Select(p => (Product: p, Perimeter: PassPerimeter.Write(p.ToPerimeter())))
            .Where(p => p.Perimeter is not null)
            .Select(p => new OnlineProduct(p.Product.Id, p.Product.Code, p.Product.Name, p.Product.DurationDays, p.Product.Variant, p.Perimeter!))
            .OrderBy(p => p.DurationDays).ThenBy(p => p.Code, StringComparer.Ordinal).ToList();
        var known = (Products: products.Select(p => p.Id).ToHashSet(), Profiles: profiles.Select(p => p.Id).ToHashSet());
        var prices = (await db.PriceGridEntries.AsNoTracking().Where(e => e.PriceGridId == grid.Id).ToListAsync(cancellationToken))
            .Where(e => known.Products.Contains(e.ProductId) && known.Profiles.Contains(e.ProfileId))
            .ToDictionary(e => (e.ProductId, e.ProfileId), e => e.PriceMillimes);
        return new OnlineCatalog(grid.Version, profiles, [.. products.Where(p => prices.Keys.Any(k => k.Item1 == p.Id))], prices);
    }

    /// <summary>Catalogue montré au public, avec les noms arabes.</summary>
    public async Task<object> PresentAsync(JanusDbContext db, int organizationId, DateOnly day, CancellationToken cancellationToken)
    {
        var arabic = await ArabicNameEndpoints.ReadAsync(db, organizationId, cancellationToken);
        return new
        {
            serviceDay = day,
            profiles = Profiles.Select(p => new { p.Code, p.Name, arabicName = arabic.GetValueOrDefault(p.Name), p.Nature, documentTypes = Janus.Domain.OnlineSales.ProofDocumentTypes.For(p.Nature) }),
            products = Products.Select(p => new
            {
                p.Code, p.Name, arabicName = arabic.GetValueOrDefault(p.Name), p.DurationDays, p.Variant, wholeNetwork = p.Perimeter == PassPerimeter.WholeNetwork,
                lines = p.Perimeter == PassPerimeter.WholeNetwork ? [] : p.Perimeter.Split(';').Select(l => l.Split(':')[0]).ToArray(),
                prices = Profiles.Where(f => PriceOf(p.Id, f.Id) is not null).Select(f => new { profileCode = f.Code, priceMillimes = PriceOf(p.Id, f.Id) })
            })
        };
    }
}
