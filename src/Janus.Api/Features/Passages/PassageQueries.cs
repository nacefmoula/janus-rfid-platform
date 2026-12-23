using Janus.Api.Infrastructure.Persistence;
using Janus.Domain.EdgeSync;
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
    HourRange? Hours = null, DateTimeOffset? Until = null);

/// <summary>Heures de la journée de service, bornes comprises : de 22 h à 1 h, la nuit reste dans la même journée.</summary>
public sealed record HourRange(int From, int To);

/// <summary>
/// Lectures groupées des passages remontés par les bornes. Un passage est accepté quand la borne a allumé le feu vert :
/// décision ACCEPTED et écriture de la carte non abandonnée. Tout le reste est un refus, compté sous son motif. Les lignes de
/// l'ancien contrat (porte-monnaie) n'ont ni section ni journée de service : elles ne sont pas comptées.
/// </summary>
public static class PassageQueries
{
    /// <summary>Bits de <c>GROUPING</c> : un bit à 1 veut dire « colonne regroupée », donc absente du regroupement.</summary>
    private const int Day = 64, Weekday = 32, Hour = 16, Line = 8, Section = 4, Product = 2, Reason = 1, All = 127;

    private const string Passages = $$"""
        SELECT e."Id", e."TerminalId", e."ServiceDay", e."LineId", e."SectionId", e."CardUid", s."ProductCode",
               coalesce(e."CorrectedOccurredAt", e."OccurredAt") AS "At",
               (e."Kind" = 'VALIDATION' AND e."Status" <> 'ABORTED' AND e."EdgeDecision" = 'ACCEPTED') AS "Accepted",
               CASE WHEN e."Kind" = 'CARD_WRITE_ABORTED' OR e."Status" = 'ABORTED' THEN '{{EdgeContractCodes.CardWriteAbortedReason}}'
                    ELSE e."EdgeReason" END AS "Reason"
        FROM "EdgePassages" e
        LEFT JOIN "Sales" s ON s."OrganizationId" = e."OrganizationId" AND s."CounterCode" = e."ContractSaleEquipmentId" AND s."SaleNumber" = e."ContractSaleNumber"
        WHERE e."OrganizationId" = @organization AND e."FormatVersion" = 2 AND e."ServiceDay" BETWEEN @from AND @to
          AND (@firstHour IS NULL OR (extract(hour FROM coalesce(e."CorrectedOccurredAt", e."OccurredAt") AT TIME ZONE @zone)::int - @dayStart + 24) % 24
              BETWEEN (@firstHour - @dayStart + 24) % 24 AND (@lastHour - @dayStart + 24) % 24)
          AND (@line IS NULL OR e."LineId" = @line) AND (@section IS NULL OR e."SectionId" = @section)
          AND (@product IS NULL OR s."ProductCode" = @product)
          AND (@last IS NULL OR coalesce(e."CorrectedOccurredAt", e."OccurredAt") <= @last)
        """;

    private const string GroupedSql = $$"""
        WITH p AS ({{Passages}}),
             q AS (SELECT "ServiceDay" AS d, extract(isodow FROM "ServiceDay")::int AS w, extract(hour FROM "At" AT TIME ZONE @zone)::int AS h,
                          "LineId" AS l, "SectionId" AS s, "ProductCode" AS p, "Reason" AS r, "Accepted" AS a FROM p)
        SELECT grouping(d, w, h, l, s, p, r) AS "Grouping", d AS "Day", w AS "Weekday", h AS "Hour", l AS "Line", s AS "Section", p AS "Product", r AS "Reason",
               (count(*) FILTER (WHERE a))::int AS "Accepted", (count(*) FILTER (WHERE NOT a))::int AS "Refused"
        FROM q GROUP BY GROUPING SETS ((), (d), (h), (w, h), (l), (l, s), (p), (r), (h, l, p, r))
        """;

    private const string CardsSql = $$"""
        SELECT count(DISTINCT "CardUid")::int AS "Value" FROM ({{Passages}}) p
        """;

    private const string UntilSql = $$"""
        SELECT (count(*) FILTER (WHERE "Accepted"))::int AS "Accepted", (count(*) FILTER (WHERE NOT "Accepted"))::int AS "Refused"
        FROM ({{Passages}}) p WHERE "At" > @after AND "At" <= @until
        """;

    private const string PositionsSql = $$"""
        SELECT DISTINCT ON ("TerminalId") "TerminalId" AS "TerminalCode", "LineId" AS "LineCode", "SectionId" AS "SectionCode", "At",
               (count(*) FILTER (WHERE "Accepted") OVER (PARTITION BY "TerminalId"))::int AS "Accepted",
               (count(*) FILTER (WHERE NOT "Accepted") OVER (PARTITION BY "TerminalId"))::int AS "Refused"
        FROM ({{Passages}}) p ORDER BY "TerminalId", "At" DESC, "Id" DESC
        """;

    private const string RecentSql = $$"""
        SELECT "Id", "At", "TerminalId" AS "TerminalCode", "LineId" AS "LineCode", "SectionId" AS "SectionCode", "Accepted", "Reason", "ProductCode",
               right("CardUid", 4) AS "CardEnd"
        FROM ({{Passages}}) p ORDER BY "At" DESC, "Id" DESC LIMIT @limit
        """;

    /// <summary>Tous les regroupements d'une période, lus en un seul parcours des passages.</summary>
    public static async Task<PassageGroups> GroupAsync(JanusDbContext db, int organizationId, PassageFilter filter, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var rows = await db.Database.SqlQueryRaw<GroupRow>(GroupedSql, Parameters(organizationId, filter, clock))
            .ToListAsync(cancellationToken);
        return new PassageGroups(rows);
    }

    /// <summary>Nombre de cartes différentes présentées sur la période.</summary>
    public static Task<int> CountCardsAsync(JanusDbContext db, int organizationId, PassageFilter filter, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        return db.Database.SqlQueryRaw<int>(CardsSql, Parameters(organizationId, filter, clock)).SingleAsync(cancellationToken);
    }

    /// <summary>Passages compris entre deux instants (le premier exclu).</summary>
    public static Task<PassageCount> CountBetweenAsync(JanusDbContext db, int organizationId, PassageFilter filter, ServiceDayClock clock, DateTimeOffset after, DateTimeOffset until, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        return db.Database.SqlQueryRaw<PassageCount>(UntilSql,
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
        Number("firstHour", filter.Hours?.From),
        Number("lastHour", filter.Hours?.To),
        new NpgsqlParameter("last", NpgsqlDbType.TimestampTz) { Value = (object?)filter.Until?.ToUniversalTime() ?? DBNull.Value },
        new NpgsqlParameter("dayStart", clock.EndTime.Hours),
        new NpgsqlParameter("zone", clock.TimeZone.Id)
    ];

    private static NpgsqlParameter Number(string name, int? value) => new(name, NpgsqlDbType.Integer) { Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter Text(string name, string? value) => new(name, NpgsqlDbType.Text) { Value = (object?)value ?? DBNull.Value };

    /// <summary>Ligne rendue par la lecture groupée ; <c>Grouping</c> dit quelles colonnes sont vides parce que regroupées.</summary>
    internal sealed record GroupRow(int Grouping, DateOnly? Day, int? Weekday, int? Hour, string? Line, string? Section, string? Product, string? Reason, int Accepted, int Refused);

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
        public IReadOnlyList<SectionPassages> Sections => [.. Of(PassageQueries.Line | PassageQueries.Section).OrderBy(r => r.Line, StringComparer.Ordinal).ThenBy(r => r.Section, StringComparer.Ordinal)
            .Select(r => new SectionPassages(r.Line!, r.Section!, r.Accepted, r.Refused))];
        /// <summary>Par produit accepté ; null quand la vente n'est pas arrivée.</summary>
        public IReadOnlyList<ProductPassages> Products => [.. Of(PassageQueries.Product).Where(r => r.Accepted > 0).OrderByDescending(r => r.Accepted).ThenBy(r => r.Product, StringComparer.Ordinal)
            .Select(r => new ProductPassages(r.Product, r.Accepted))];
        /// <summary>Par motif de refus.</summary>
        public IReadOnlyList<RefusalPassages> Refusals => [.. Of(PassageQueries.Reason).Where(r => r.Refused > 0).OrderByDescending(r => r.Refused).ThenBy(r => r.Reason, StringComparer.Ordinal)
            .Select(r => new RefusalPassages(r.Reason!, r.Refused))];

        /// <summary>Par heure, ligne et produit ou motif de refus.</summary>
        public IReadOnlyList<PassageCell> Cells => [.. Of(PassageQueries.Hour | PassageQueries.Line | PassageQueries.Product | PassageQueries.Reason)
            .SelectMany(r => new[] { new PassageCell(r.Hour!.Value, r.Line!, r.Product, null, r.Accepted), new PassageCell(r.Hour!.Value, r.Line!, null, r.Reason, r.Refused) })
            .Where(c => c.Count > 0)
            .OrderBy(c => c.Hour).ThenBy(c => c.LineCode, StringComparer.Ordinal).ThenBy(c => c.ProductCode, StringComparer.Ordinal).ThenBy(c => c.Refusal, StringComparer.Ordinal)];

        private IEnumerable<GroupRow> Of(int columns) => _rows.Where(r => r.Grouping == (All & ~columns));
    }
}
