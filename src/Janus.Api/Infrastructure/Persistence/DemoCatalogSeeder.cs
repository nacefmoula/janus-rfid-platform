using Janus.Domain.Catalog;
using Janus.Domain.Network;
using Janus.Domain.Organizations;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Infrastructure.Persistence;

/// <summary>
/// Catalogue de démonstration (Development uniquement, lot 7.1b) pour l'organisation DEMO-TRANSIT : profils, produits et
/// une grille de prix. <b>Toutes ces valeurs sont fictives</b> (noms de produits, fins d'année, prix, frais de carte) : elles
/// servent à montrer le modèle et ne décrivent aucune offre réelle de la SORETRAK. Les produits par ligne s'appuient sur
/// les lignes réelles chargées par <see cref="DemoNetworkSeeder"/> (sections fictives). Rien n'est chargé hors Development.
/// </summary>
public static class DemoCatalogSeeder
{
    /// <summary>Motif inscrit sur chaque élément chargé.</summary>
    public const string SeedReason = "Démonstration : valeurs fictives (profils, produits, prix et frais de carte)";

    /// <summary>Profils de démonstration : code, nature, nom, fin d'année.</summary>
    public static IReadOnlyList<(string Code, string Nature, string Name, EndOfYear? EndOfYear)> DemoProfiles { get; } =
    [
        ("CIVIL", ProfileNatures.Civil, "Civil", null),
        ("SCOLAIRE", ProfileNatures.School, "Scolaire", new EndOfYear(6, 30)),
        ("UNIVERSITAIRE", ProfileNatures.University, "Universitaire", new EndOfYear(7, 31)),
        ("GRAT-MILITAIRE", ProfileNatures.Free, "Gratuité militaire", null),
        ("GRAT-HANDICAP", ProfileNatures.Free, "Gratuité personne handicapée", null)
    ];

    /// <summary>Produits de démonstration : code, nom, durée, variante, ligne (null = tout le réseau).</summary>
    public static IReadOnlyList<(string Code, string Name, int Days, string Variant, string? Line)> DemoProducts { get; } =
    [
        ("RESEAU-30", "Réseau 30 jours", 30, ProductVariants.AllDays, null),
        ("RESEAU-365", "Réseau 365 jours", 365, ProductVariants.AllDays, null),
        ("L264-7", "Ligne 264, 7 jours", 7, ProductVariants.AllDays, "264"),
        ("L264-30", "Ligne 264, 30 jours", 30, ProductVariants.AllDays, "264"),
        ("L3-DIM-30", "Ligne 3, dimanches et fériés, 30 jours", 30, ProductVariants.SundaysAndHolidays, "3")
    ];

    /// <summary>Prix fictifs en millimes, par produit, pour les profils CIVIL, SCOLAIRE et UNIVERSITAIRE ; les gratuités sont à 0.</summary>
    public static IReadOnlyDictionary<string, (int Civil, int School, int University)> DemoPrices { get; } = new Dictionary<string, (int, int, int)>
    {
        ["RESEAU-30"] = (60_000, 20_000, 30_000),
        ["RESEAU-365"] = (600_000, 200_000, 300_000),
        ["L264-7"] = (12_000, 4_000, 6_000),
        ["L264-30"] = (40_000, 13_000, 20_000),
        ["L3-DIM-30"] = (10_000, 3_000, 5_000)
    };

    /// <summary>Frais fictifs de nouvelle carte, en millimes.</summary>
    public const int DemoNewCardFeeMillimes = 5_000;

    /// <summary>Charge le catalogue si l'organisation de démonstration n'a encore aucun profil.</summary>
    /// <param name="db">Contexte.</param>
    /// <param name="serviceDay">Journée en cours : première journée d'effet des profils et de la grille (chargement initial).</param>
    /// <param name="now">Horodatage serveur.</param>
    public static async Task SeedDemoCatalogIfEmptyAsync(JanusDbContext db, DateOnly serviceDay, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(db);
        var organizationId = OrganizationDefaults.DemoOrganizationId;
        if (await db.Profiles.AnyAsync(p => p.OrganizationId == organizationId))
            return;

        var profiles = new Dictionary<string, Profile>(StringComparer.Ordinal);
        foreach (var (code, nature, name, endOfYear) in DemoProfiles)
        {
            var profile = new Profile { OrganizationId = organizationId, Code = code, Nature = nature, CreatedBy = DemoNetworkSeeder.SeedActor, CreatedAt = now };
            db.Profiles.Add(profile);
            await db.SaveChangesAsync();
            db.ProfileVersions.Add(new ProfileVersion
            {
                OrganizationId = organizationId,
                ProfileId = profile.Id,
                Version = 1,
                EffectiveFrom = serviceDay,
                Status = ProfileStatuses.Active,
                Name = name,
                EndOfYearMonth = endOfYear?.Month,
                EndOfYearDay = endOfYear?.Day,
                Reason = SeedReason,
                CreatedBy = DemoNetworkSeeder.SeedActor,
                CreatedAt = now
            });
            profiles[code] = profile;
        }
        await db.SaveChangesAsync();

        // Périmètre par ligne : toutes les sections de la dernière version publiée de la ligne de démonstration.
        var lineCodes = await db.NetworkLines.AsNoTracking().Where(l => l.OrganizationId == organizationId).ToDictionaryAsync(l => l.Id, l => l.Code);
        var lineVersions = await db.NetworkLineVersions.AsNoTracking().Include(v => v.Sections)
            .Where(v => v.OrganizationId == organizationId)
            .ToListAsync();
        var lineSections = lineVersions.Select(v => new { Code = lineCodes[v.LineId], Version = v }).ToList();
        var products = new Dictionary<string, Product>(StringComparer.Ordinal);
        foreach (var (code, name, days, variant, line) in DemoProducts)
        {
            var product = new Product
            {
                OrganizationId = organizationId,
                Code = code,
                Name = name,
                DurationDays = days,
                Variant = variant,
                WholeNetwork = line is null,
                Reason = SeedReason,
                CreatedBy = DemoNetworkSeeder.SeedActor,
                CreatedAt = now
            };
            if (line is not null)
            {
                var latest = lineSections.Where(x => x.Code == line).MaxBy(x => x.Version.Version)
                    ?? throw new InvalidOperationException($"Demo line '{line}' is missing: seed the demo network first.");
                foreach (var section in latest.Version.Sections.OrderBy(s => s.Position))
                    product.Sections.Add(new ProductSection { OrganizationId = organizationId, LineCode = line, SectionCode = section.Code });
            }
            db.Products.Add(product);
            products[code] = product;
        }
        await db.SaveChangesAsync();

        var grid = new PriceGrid
        {
            OrganizationId = organizationId,
            Version = 1,
            EffectiveFrom = serviceDay,
            NewCardFeeMillimes = DemoNewCardFeeMillimes,
            Reason = SeedReason,
            CreatedBy = DemoNetworkSeeder.SeedActor,
            CreatedAt = now
        };
        foreach (var (productCode, (civil, school, university)) in DemoPrices)
        {
            foreach (var profile in profiles.Values)
            {
                var price = profile.Nature switch
                {
                    ProfileNatures.Civil => civil,
                    ProfileNatures.School => school,
                    ProfileNatures.University => university,
                    _ => 0
                };
                grid.Entries.Add(new PriceGridEntry { OrganizationId = organizationId, ProductId = products[productCode].Id, ProfileId = profile.Id, PriceMillimes = price });
            }
        }
        db.PriceGrids.Add(grid);
        await db.SaveChangesAsync();
    }
}
