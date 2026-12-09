using System.Text.Json;
using Janus.Domain.Network;
using Janus.Domain.Organizations;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Infrastructure.Persistence;

/// <summary>
/// Réseau de démonstration (Development uniquement, lot 7.1a), chargé depuis <c>docs/data/lignes-demo-soretrak.json</c>
/// (ressource embarquée). Ce qui est réel et ce qui ne l'est pas :
/// <list type="bullet">
/// <item>RÉELS : les 5 lignes du réseau de bus de Kairouan exploité par la SORETRAK (3, 264, 316, 320, 360), leur nom,
/// leurs arrêts et l'ordre des arrêts, relevés sur les pages publiques Moovit des lignes (source citée dans le fichier).</item>
/// <item>FICTIFS : le découpage en sections (une section par arrêt, hypothèse de démonstration) et les codes de section
/// S01, S02… La grille officielle des sections de la SORETRAK reste à intégrer (GTFS officiel publié sur
/// catalog.data.gov.tn).</item>
/// </list>
/// Les lignes sont rattachées à l'organisation de démonstration DEMO-TRANSIT : aucune organisation n'est présentée
/// comme étant la SORETRAK. Rien n'est chargé hors Development.
/// </summary>
public static class DemoNetworkSeeder
{
    /// <summary>Nom logique de la ressource embarquée (voir Janus.Api.csproj).</summary>
    public const string ResourceName = "Janus.Api.DemoData.lignes-demo-soretrak.json";

    /// <summary>Motif inscrit sur chaque version chargée.</summary>
    public const string SeedReason = "Démonstration : ligne et arrêts réels SORETRAK (source Moovit) ; sections fictives (une par arrêt)";

    /// <summary>Acteur inscrit sur chaque ligne chargée.</summary>
    public const string SeedActor = "SEED";

    /// <summary>Charge le réseau de démonstration si l'organisation de démonstration n'a encore aucune ligne.</summary>
    /// <param name="db">Contexte (rôle de migration ou runtime).</param>
    /// <param name="serviceDay">Journée de service en cours : première journée d'effet des lignes chargées.</param>
    /// <param name="now">Horodatage serveur.</param>
    public static async Task SeedDemoNetworkIfEmptyAsync(JanusDbContext db, DateOnly serviceDay, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(db);
        var organizationId = OrganizationDefaults.DemoOrganizationId;
        if (await db.NetworkLines.AnyAsync(l => l.OrganizationId == organizationId))
            return;

        foreach (var demo in ReadDemoLines())
        {
            var line = new NetworkLine { OrganizationId = organizationId, Code = demo.Code, CreatedBy = SeedActor, CreatedAt = now };
            db.NetworkLines.Add(line);
            await db.SaveChangesAsync();

            // Chargement initial : la première version prend effet à la journée en cours (aucun passage ne dépend encore
            // du référentiel). Toute publication ultérieure passe par l'API et prend effet au plus tôt le lendemain.
            var version = new NetworkLineVersion
            {
                OrganizationId = organizationId,
                LineId = line.Id,
                Version = 1,
                EffectiveFrom = serviceDay,
                Status = LineStatuses.Active,
                Name = demo.Name,
                Reason = SeedReason,
                CreatedBy = SeedActor,
                CreatedAt = now
            };
            for (var i = 0; i < demo.Stops.Count; i++)
                version.Sections.Add(new NetworkSection { OrganizationId = organizationId, Position = i + 1, Code = SectionCode(i + 1), Name = demo.Stops[i] });
            db.NetworkLineVersions.Add(version);
            await db.SaveChangesAsync();
        }
    }

    /// <summary>Source officielle des jours fériés fixes (inscrite comme motif de chaque ajout).</summary>
    public const string FixedHolidaysSource = "Jour férié fixe officiel (décret présidentiel n° 2021-223 du 7 décembre 2021)";

    /// <summary>
    /// Jours fériés fixes officiels de Tunisie (décret présidentiel n° 2021-223 du 7 décembre 2021) : depuis ce décret, la
    /// fête de la Révolution est le 17 décembre et le 14 janvier n'est plus férié. Les fêtes religieuses, dont la date suit
    /// le calendrier lunaire, ne sont pas chargées : la société les ajoute chaque année.
    /// </summary>
    public static IReadOnlyList<(int Month, int Day, string Name)> FixedHolidays { get; } =
    [
        (1, 1, "Jour de l'An"),
        (3, 20, "Fête de l'Indépendance"),
        (4, 9, "Fête des Martyrs"),
        (5, 1, "Fête du Travail"),
        (7, 25, "Fête de la République"),
        (8, 13, "Fête de la Femme"),
        (10, 15, "Fête de l'Évacuation"),
        (12, 17, "Fête de la Révolution")
    ];

    /// <summary>
    /// Charge les jours fériés fixes de l'année en cours et de l'année suivante, à partir de la journée en cours, si
    /// l'organisation de démonstration n'a encore aucun événement de calendrier. Pas de répétition automatique : les
    /// années suivantes s'ajoutent par l'API.
    /// </summary>
    public static async Task SeedDemoHolidaysIfEmptyAsync(JanusDbContext db, DateOnly serviceDay, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(db);
        var organizationId = OrganizationDefaults.DemoOrganizationId;
        if (await db.PublicHolidayEvents.AnyAsync(e => e.OrganizationId == organizationId))
            return;

        foreach (var day in FixedHolidayDays(serviceDay))
        {
            db.PublicHolidayEvents.Add(new PublicHolidayEvent
            {
                OrganizationId = organizationId,
                Day = day.Day,
                Action = HolidayActions.Added,
                Name = day.Name,
                Reason = FixedHolidaysSource,
                CreatedBy = SeedActor,
                CreatedAt = now
            });
        }
        await db.SaveChangesAsync();
    }

    /// <summary>Jours fériés fixes de l'année de <paramref name="serviceDay"/> et de la suivante, à partir de cette journée.</summary>
    public static IReadOnlyList<(DateOnly Day, string Name)> FixedHolidayDays(DateOnly serviceDay) =>
        [.. new[] { serviceDay.Year, serviceDay.Year + 1 }
            .SelectMany(year => FixedHolidays.Select(h => (Day: new DateOnly(year, h.Month, h.Day), h.Name)))
            .Where(h => h.Day >= serviceDay)
            .OrderBy(h => h.Day)];


    public static string SectionCode(int position) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"S{position:00}");

    /// <summary>Lit et contrôle les lignes du fichier de démonstration.</summary>
    /// <exception cref="InvalidOperationException">Ressource absente ou donnée invalide.</exception>
    public static IReadOnlyList<DemoLine> ReadDemoLines()
    {
        using var stream = typeof(DemoNetworkSeeder).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{ResourceName}' is missing.");
        using var document = JsonDocument.Parse(stream);
        var lines = new List<DemoLine>();
        foreach (var element in document.RootElement.GetProperty("lignes").EnumerateArray())
        {
            var code = NetworkCodes.Normalize(element.GetProperty("code").GetString());
            var name = NetworkCodes.NormalizeName(element.GetProperty("nom").GetString());
            var stops = element.GetProperty("arrets").EnumerateArray().Select(s => NetworkCodes.NormalizeName(s.GetString())).ToList();
            if (!NetworkCodes.IsValid(code) || name is null || stops.Count == 0 || stops.Count > LineVersionRules.MaxSectionsPerLine || stops.Any(s => s is null))
                throw new InvalidOperationException($"Demo line '{code}' in '{ResourceName}' is invalid.");
            lines.Add(new DemoLine(code!, name, stops.Select(s => s!).ToList()));
        }
        return lines;
    }
}

/// <summary>Ligne de démonstration : code et nom réels, arrêts réels dans l'ordre (sections fictives : une par arrêt).</summary>
public sealed record DemoLine(string Code, string Name, IReadOnlyList<string> Stops);
