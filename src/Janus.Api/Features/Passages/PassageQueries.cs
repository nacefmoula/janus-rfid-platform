using Janus.Api.Infrastructure.Persistence;
using Janus.Domain.Catalog;
using Janus.Domain.EdgeSync;
using Janus.Domain.Network;
using Janus.Domain.Passes;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Janus.Api.Features.Passages;

/// <summary>
/// Période et filtres d'une lecture de la fréquentation, déjà contrôlés. <paramref name="Until"/> écarte ce qui vient après cet
/// instant : il coupe la dernière journée quand elle se compare à une journée en cours.
/// </summary>
public sealed record PassageFilter(DateOnly From, DateOnly To, string? LineCode, string? SectionCode, string? ProductCode,
    HourRange? Hours = null, DateTimeOffset? Until = null, string? Source = null);

/// <summary>Heures de la journée de service, bornes comprises : de 22 h à 1 h, la nuit reste dans la même journée.</summary>
public sealed record HourRange(int From, int To);

/// <summary>
/// Lectures groupées des trajets : cartes et titres QR lus par les bornes (ADR-022), et montées scannées avec un titre numérique (ADR-021). Une montée n'est
/// jamais un refus : l'autocollant compte, il ne décide pas. Un passage est accepté quand la borne a allumé le feu vert :
/// décision ACCEPTED et écriture de la carte non abandonnée. Tout le reste est un refus, compté sous son motif. Les lignes de
/// l'ancien contrat (porte-monnaie) n'ont ni section ni journée de service : elles ne sont pas comptées.
/// </summary>
public static class PassageQueries
{
    /// <summary>Bits de <c>GROUPING</c> : un bit à 1 veut dire « colonne regroupée », donc absente du regroupement.</summary>
    private const int Day = 128, Weekday = 64, Hour = 32, Line = 16, Section = 8, Product = 4, Reason = 2, Source = 1, All = 255;

    /// <summary>Passages aux bornes.</summary>
    private const string Taps = $$"""
        SELECT e."Id", e."TerminalId", e."ServiceDay", e."LineId", e."SectionId", e."CardUid" AS "Holder", s."ProductCode",
               coalesce(e."CorrectedOccurredAt", e."OccurredAt") AS "At",
               (e."Kind" = 'VALIDATION' AND e."Status" <> 'ABORTED' AND e."EdgeDecision" = 'ACCEPTED') AS "Accepted",
               CASE WHEN e."Kind" = 'CARD_WRITE_ABORTED' OR e."Status" = 'ABORTED' THEN '{{EdgeContractCodes.CardWriteAbortedReason}}'
                    ELSE e."EdgeReason" END AS "Reason", '{{JourneySources.Card}}' AS "Source"
        FROM "EdgePassages" e
        LEFT JOIN "Sales" s ON s."OrganizationId" = e."OrganizationId" AND s."CounterCode" = e."ContractSaleEquipmentId" AND s."SaleNumber" = e."ContractSaleNumber"
        WHERE e."OrganizationId" = @organization AND e."FormatVersion" = 2 AND e."ServiceDay" BETWEEN @from AND @to
        """;

    /// <summary>Titres QR lus par les bornes. Le feu a déjà décidé : vert est un trajet, rouge un refus.</summary>
    private const string Readings = $$"""
        SELECT r."Id", r."TerminalId", r."ServiceDay", r."LineCode" AS "LineId", r."SectionCode" AS "SectionId", 'P' || r."PassId" AS "Holder", p."ProductCode",
               r."OccurredAt" AS "At", r."Accepted", r."Reason", '{{JourneySources.Reader}}' AS "Source"
        FROM "PassPassages" r LEFT JOIN "DigitalPasses" p ON p."Id" = r."PassId"
        WHERE r."OrganizationId" = @organization AND r."ServiceDay" BETWEEN @from AND @to
        """;

    /// <summary>
    /// Montées scannées qui comptent (ADR-021) : le titre couvrait la journée et n'était pas bloqué, et son scan précédent dans ce bus a au
    /// moins dix minutes. Une borne qui a lu ce titre au même moment sur cette ligne compte déjà le trajet, avec son arrêt. Toutes restent en base ; c'est la lecture qui choisit. La veille est lue aussi, pour un trajet à cheval sur deux journées.
    /// </summary>
    private const string Boardings = $$"""
        SELECT b."Id", v."Code" AS "TerminalId", b."ServiceDay", coalesce(b."LineCode", '{{JourneySources.UnknownLine}}') AS "LineId", NULL AS "SectionId", 'P' || b."PassId" AS "Holder",
               p."ProductCode", b."BoardedAt" AS "At", true AS "Accepted", '{{JourneySources.Boarded}}' AS "Reason", '{{JourneySources.Pass}}' AS "Source"
        FROM (SELECT *, lag("BoardedAt") OVER (PARTITION BY "PassId", "VehicleId" ORDER BY "BoardedAt", "Id") AS "Before"
              FROM "Boardings" WHERE "OrganizationId" = @organization AND "ServiceDay" BETWEEN @from - 1 AND @to) b
        JOIN "DigitalPasses" p ON p."Id" = b."PassId"
        JOIN "Vehicles" v ON v."Id" = b."VehicleId"
        WHERE b."ServiceDay" >= @from AND (b."Before" IS NULL OR b."Before" <= b."BoardedAt" - interval '10 minutes')
          AND b."ServiceDay" BETWEEN p."FirstServiceDay" AND p."LastServiceDay" AND (p."BlockedAt" IS NULL OR b."BoardedAt" < p."BlockedAt")
          AND (p."Variant" <> '{{ProductVariants.SundaysAndHolidays}}' OR extract(isodow FROM b."ServiceDay") = 7
               OR (SELECT h."Action" FROM "PublicHolidayEvents" h WHERE h."OrganizationId" = @organization AND h."Day" = b."ServiceDay" ORDER BY h."Id" DESC LIMIT 1) = '{{HolidayActions.Added}}')
          AND NOT EXISTS (SELECT 1 FROM "PassPassages" r WHERE r."PassId" = b."PassId" AND r."Accepted" AND (b."LineCode" IS NULL OR r."LineCode" = b."LineCode")
                          AND r."OccurredAt" > b."BoardedAt" - interval '10 minutes' AND r."OccurredAt" < b."BoardedAt" + interval '10 minutes')
        """;

    private const string Passages = $$"""
        SELECT * FROM ({{Taps}} UNION ALL {{Readings}} UNION ALL {{Boardings}}) j
        WHERE (@firstHour IS NULL OR (extract(hour FROM j."At" AT TIME ZONE @zone)::int - @dayStart + 24) % 24
              BETWEEN (@firstHour - @dayStart + 24) % 24 AND (@lastHour - @dayStart + 24) % 24)
          AND (@line IS NULL OR j."LineId" = @line) AND (@section IS NULL OR j."SectionId" = @section)
          AND (@product IS NULL OR j."ProductCode" = @product)
          AND (@last IS NULL OR j."At" <= @last) AND (@source IS NULL OR j."Source" = @source)
        """;

    private const string GroupedSql = $$"""
        WITH p AS ({{Passages}}),
             q AS (SELECT "ServiceDay" AS d, extract(isodow FROM "ServiceDay")::int AS w, extract(hour FROM "At" AT TIME ZONE @zone)::int AS h,
                          "LineId" AS l, "SectionId" AS s, "ProductCode" AS p, "Reason" AS r, "Source" AS o, "Accepted" AS a FROM p)
        SELECT grouping(d, w, h, l, s, p, r, o) AS "Grouping", d AS "Day", w AS "Weekday", h AS "Hour", l AS "Line", s AS "Section", p AS "Product", r AS "Reason", o AS "Source",
               (count(*) FILTER (WHERE a))::int AS "Accepted", (count(*) FILTER (WHERE NOT a))::int AS "Refused"
        FROM q GROUP BY GROUPING SETS ((), (d), (h), (w, h), (l), (l, s), (p), (r), (o), (h, l, p, r, o))
        """;

    private const string HoldersSql = $$"""
        SELECT "Source", count(DISTINCT "Holder")::int AS "Count" FROM ({{Passages}}) p GROUP BY "Source"
        """;

    private const string UntilSql = $$"""
        SELECT (count(*) FILTER (WHERE "Accepted"))::int AS "Accepted", (count(*) FILTER (WHERE NOT "Accepted"))::int AS "Refused",
               (count(*) FILTER (WHERE "Source" = '{{JourneySources.Pass}}'))::int AS "Boardings"
        FROM ({{Passages}}) p WHERE "At" > @after AND "At" <= @until
        """;

    // Une borne connaît son arrêt ; un bus à autocollant, non : il n'est jamais posé sur la carte.
    private const string PositionsSql = $$"""
        SELECT DISTINCT ON ("TerminalId") "TerminalId" AS "TerminalCode", "LineId" AS "LineCode", "SectionId" AS "SectionCode", "At",
               (count(*) FILTER (WHERE "Accepted") OVER (PARTITION BY "TerminalId"))::int AS "Accepted",
               (count(*) FILTER (WHERE NOT "Accepted") OVER (PARTITION BY "TerminalId"))::int AS "Refused"
        FROM ({{Passages}}) p WHERE "Source" <> '{{JourneySources.Pass}}' ORDER BY "TerminalId", "At" DESC, "Id" DESC
        """;

    private const string BusesSql = $$"""
        SELECT count(DISTINCT "TerminalId")::int AS "Value" FROM ({{Passages}}) p WHERE "Source" = '{{JourneySources.Pass}}'
        """;

    private const string RecentSql = $$"""
        SELECT "Id", "At", "TerminalId" AS "TerminalCode", "LineId" AS "LineCode", "SectionId" AS "SectionCode", "Accepted", "Reason", "ProductCode",
               CASE WHEN "Source" = '{{JourneySources.Card}}' THEN right("Holder", 4) END AS "CardEnd", "Source"
        FROM ({{Passages}}) p ORDER BY "At" DESC, "Id" DESC LIMIT @limit
        """;

    // Une personne contrôlée deux fois le même jour sur la même ligne ne compte qu'une fois.
    private const string CoverageSql = $$"""
        WITH c AS (SELECT DISTINCT ON (c."PassId", c."ServiceDay", c."LineCode") c."PassId", c."CheckedAt",
                          EXISTS (SELECT 1 FROM "PassCredentials" k WHERE k."Code" = c."CredentialCode" AND k."Kind" = '{{PassKinds.Paper}}') AS "Paper"
                   FROM "PassChecks" c
                   WHERE c."OrganizationId" = @organization AND c."ServiceDay" BETWEEN @from AND @to AND c."Reason" = '{{PassReasons.Valid}}' AND c."PassId" IS NOT NULL
                     AND (@line IS NULL OR c."LineCode" = @line)
                   ORDER BY c."PassId", c."ServiceDay", c."LineCode", c."CheckedAt")
        SELECT count(*)::int AS "Checked", (count(*) FILTER (WHERE EXISTS (SELECT 1 FROM "Boardings" b WHERE b."PassId" = c."PassId"
                   AND b."BoardedAt" BETWEEN c."CheckedAt" - interval '3 hours' AND c."CheckedAt")
                   OR EXISTS (SELECT 1 FROM "PassPassages" r WHERE r."PassId" = c."PassId" AND r."Accepted"
                   AND r."OccurredAt" BETWEEN c."CheckedAt" - interval '3 hours' AND c."CheckedAt")))::int AS "Scanned",
               (count(*) FILTER (WHERE "Paper"))::int AS "Paper"
        FROM c
        """;

    /// <summary>Tous les regroupements d'une période, lus en un seul parcours des passages.</summary>
    public static async Task<PassageGroups> GroupAsync(JanusDbContext db, int organizationId, PassageFilter filter, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var rows = await db.Database.SqlQueryRaw<GroupRow>(GroupedSql, Parameters(organizationId, filter, clock))
            .ToListAsync(cancellationToken);
        return new PassageGroups(rows);
    }

    /// <summary>Cartes et titres différents vus sur la période, par origine.</summary>
    public static Task<List<HolderCount>> CountHoldersAsync(JanusDbContext db, int organizationId, PassageFilter filter, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        return db.Database.SqlQueryRaw<HolderCount>(HoldersSql, Parameters(organizationId, filter, clock)).ToListAsync(cancellationToken);
    }

    /// <summary>Trajets faits avec un titre numérique, à une borne ou par autocollant, par ligne ; <see cref="JourneySources.UnknownLine"/> pour un bus sans ligne.</summary>
    public static Task<Dictionary<string, long>> BoardingsByLineAsync(JanusDbContext db, int organizationId, DateOnly from, DateOnly to, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        return db.Database.SqlQueryRaw<LineCount>($$"""SELECT "LineId" AS "Line", count(*) AS "Count" FROM ({{Readings}} UNION ALL {{Boardings}}) b WHERE "Accepted" GROUP BY "LineId" """, Parameters(organizationId, new PassageFilter(from, to, null, null, null), clock))
            .ToDictionaryAsync(r => r.Line, r => r.Count, cancellationToken);
    }

    /// <summary>Bus différents scannés.</summary>
    public static Task<int> CountBusesAsync(JanusDbContext db, int organizationId, PassageFilter filter, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        return db.Database.SqlQueryRaw<int>(BusesSql, Parameters(organizationId, filter, clock)).SingleAsync(cancellationToken);
    }

    /// <summary>Voyageurs contrôlés avec un titre valable, et combien avaient scanné leur bus ou montré leur code à la borne.</summary>
    public static Task<ScanCoverage> CoverageAsync(JanusDbContext db, int organizationId, PassageFilter filter, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        return db.Database.SqlQueryRaw<ScanCoverage>(CoverageSql, Parameters(organizationId, filter, clock)).SingleAsync(cancellationToken);
    }

    /// <summary>Passages compris entre deux instants (le premier exclu).</summary>
    public static Task<PassageMoment> CountBetweenAsync(JanusDbContext db, int organizationId, PassageFilter filter, ServiceDayClock clock, DateTimeOffset after, DateTimeOffset until, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        return db.Database.SqlQueryRaw<PassageMoment>(UntilSql,
            [.. Parameters(organizationId, filter, clock), new NpgsqlParameter("after", after.ToUniversalTime()), new NpgsqlParameter("until", until.ToUniversalTime())]).SingleAsync(cancellationToken);
    }

    /// <summary>Dernier endroit connu de chaque borne.</summary>
    public static Task<List<TerminalPosition>> PositionsAsync(JanusDbContext db, int organizationId, PassageFilter filter, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        return db.Database.SqlQueryRaw<TerminalPosition>(PositionsSql, Parameters(organizationId, filter, clock)).ToListAsync(cancellationToken);
    }

    /// <summary>Derniers passages, le plus récent d'abord.</summary>
    public static Task<List<RecentPassage>> RecentAsync(JanusDbContext db, int organizationId, PassageFilter filter, ServiceDayClock clock, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        return db.Database.SqlQueryRaw<RecentPassage>(RecentSql, [.. Parameters(organizationId, filter, clock), new NpgsqlParameter("limit", limit)]).ToListAsync(cancellationToken);
    }

    private static object[] Parameters(int organizationId, PassageFilter filter, ServiceDayClock clock) =>
    [
        new NpgsqlParameter("organization", organizationId),
        new NpgsqlParameter("from", filter.From),
        new NpgsqlParameter("to", filter.To),
        Text("line", filter.LineCode),
        Text("section", filter.SectionCode),
        Text("product", filter.ProductCode),
        Text("source", filter.Source),
        Number("firstHour", filter.Hours?.From),
        Number("lastHour", filter.Hours?.To),
        new NpgsqlParameter("last", NpgsqlDbType.TimestampTz) { Value = (object?)filter.Until?.ToUniversalTime() ?? DBNull.Value },
        new NpgsqlParameter("dayStart", clock.EndTime.Hours),
        new NpgsqlParameter("zone", clock.TimeZone.Id)
    ];

    private static NpgsqlParameter Number(string name, int? value) => new(name, NpgsqlDbType.Integer) { Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter Text(string name, string? value) => new(name, NpgsqlDbType.Text) { Value = (object?)value ?? DBNull.Value };

    /// <summary>Ligne rendue par la lecture groupée ; <c>Grouping</c> dit quelles colonnes sont vides parce que regroupées.</summary>
    internal sealed record GroupRow(int Grouping, DateOnly? Day, int? Weekday, int? Hour, string? Line, string? Section, string? Product, string? Reason, string? Source, int Accepted, int Refused);

    internal sealed record LineCount(string Line, long Count);

    /// <summary>Trajets d'une origine.</summary>
    public sealed record SourceCount(string Source, int Accepted, int Refused);

    /// <summary>Cartes ou titres différents d'une origine.</summary>
    public sealed record HolderCount(string Source, int Count);

    /// <summary>Regroupements d'une période.</summary>
    public sealed class PassageGroups
    {
        private readonly List<GroupRow> _rows;

        internal PassageGroups(List<GroupRow> rows) => _rows = rows;

        /// <summary>Total de la période.</summary>
        public PassageCount Total => Of(0).Select(r => new PassageCount(r.Accepted, r.Refused)).SingleOrDefault() ?? new PassageCount(0, 0);
        /// <summary>Par journée.</summary>
        public IReadOnlyList<DayPassages> Days => [.. Of(PassageQueries.Day).OrderBy(r => r.Day).Select(r => new DayPassages(r.Day!.Value, r.Accepted, r.Refused))];
        /// <summary>Par heure.</summary>
        public IReadOnlyList<HourPassages> Hours => [.. Of(PassageQueries.Hour).OrderBy(r => r.Hour).Select(r => new HourPassages(r.Hour!.Value, r.Accepted, r.Refused))];
        /// <summary>Par jour de la semaine et heure.</summary>
        public IReadOnlyList<WeekHourPassages> WeekHours => [.. Of(PassageQueries.Weekday | PassageQueries.Hour).OrderBy(r => r.Weekday).ThenBy(r => r.Hour)
            .Select(r => new WeekHourPassages(r.Weekday!.Value, r.Hour!.Value, r.Accepted, r.Refused))];
        /// <summary>Par ligne, la plus fréquentée d'abord.</summary>
        public IReadOnlyList<LinePassages> Lines => [.. Of(PassageQueries.Line).OrderByDescending(r => r.Accepted).ThenBy(r => r.Line, StringComparer.Ordinal)
            .Select(r => new LinePassages(r.Line!, r.Accepted, r.Refused))];
        /// <summary>Par section, dans l'ordre des codes.</summary>
        public IReadOnlyList<SectionPassages> Sections => [.. Of(PassageQueries.Line | PassageQueries.Section).Where(r => r.Section is not null).OrderBy(r => r.Line, StringComparer.Ordinal).ThenBy(r => r.Section, StringComparer.Ordinal)
            .Select(r => new SectionPassages(r.Line!, r.Section!, r.Accepted, r.Refused))];
        /// <summary>Par produit accepté ; null quand la vente n'est pas arrivée.</summary>
        public IReadOnlyList<ProductPassages> Products => [.. Of(PassageQueries.Product).Where(r => r.Accepted > 0).OrderByDescending(r => r.Accepted).ThenBy(r => r.Product, StringComparer.Ordinal)
            .Select(r => new ProductPassages(r.Product, r.Accepted))];
        /// <summary>Par origine : carte ou titre QR à une borne, ou autocollant.</summary>
        public IReadOnlyList<SourceCount> Sources => [.. Of(PassageQueries.Source).OrderBy(r => r.Source, StringComparer.Ordinal).Select(r => new SourceCount(r.Source!, r.Accepted, r.Refused))];
        /// <summary>Par motif de refus.</summary>
        public IReadOnlyList<RefusalPassages> Refusals => [.. Of(PassageQueries.Reason).Where(r => r.Refused > 0).OrderByDescending(r => r.Refused).ThenBy(r => r.Reason, StringComparer.Ordinal)
            .Select(r => new RefusalPassages(r.Reason!, r.Refused))];

        /// <summary>Par heure, ligne et produit ou motif de refus.</summary>
        public IReadOnlyList<PassageCell> Cells => [.. Of(PassageQueries.Hour | PassageQueries.Line | PassageQueries.Product | PassageQueries.Reason | PassageQueries.Source)
            .SelectMany(r => new[] { new PassageCell(r.Hour!.Value, r.Line!, r.Product, null, r.Accepted, r.Source!), new PassageCell(r.Hour!.Value, r.Line!, null, r.Reason, r.Refused, r.Source!) })
            .Where(c => c.Count > 0)
            .OrderBy(c => c.Hour).ThenBy(c => c.LineCode, StringComparer.Ordinal).ThenBy(c => c.ProductCode, StringComparer.Ordinal).ThenBy(c => c.Refusal, StringComparer.Ordinal).ThenBy(c => c.Source, StringComparer.Ordinal)];

        private IEnumerable<GroupRow> Of(int columns) => _rows.Where(r => r.Grouping == (All & ~columns));
    }
}
