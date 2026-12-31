using Janus.Api.Features.Network;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Accounts;
using Janus.Domain.Network;
using Janus.Domain.Subscriptions;

namespace Janus.Api.Features.Passages;

/// <summary>
/// Fréquentation d'une société, comptée sur les passages remontés par les bornes et les montées scannées : réseau en direct et statistiques d'une
/// période. Lecture seule ; aucun montant, aucune identité de voyageur.
/// </summary>
public static class PassageEndpoints
{
    /// <summary>Période maximale d'une lecture, en journées (une année bissextile).</summary>
    public const int MaxDays = 366;
    /// <summary>Nombre de passages récents rendus par la vue en direct.</summary>
    public const int RecentPassages = 30;

    /// <summary>Enregistre les routes.</summary>
    public static IEndpointRouteBuilder MapPassageEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/organizations/{organizationCode}/passages/live", LiveAsync)
            .RequireAuthorization(AccountPermissions.DashboardRead)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);
        endpoints.MapGet("/api/organizations/{organizationCode}/passages/statistics", StatisticsAsync)
            .RequireAuthorization(AccountPermissions.DashboardRead)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);
        return endpoints;
    }

    private static async Task<IResult> LiveAsync(
        string organizationCode, JanusDbContext db, TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        var now = timeProvider.GetUtcNow();
        var today = clock.ServiceDayOf(now);
        var filter = Whole(today);
        var lastWeek = today.AddDays(-7);

        var groups = await PassageQueries.GroupAsync(db, organization.Id, filter, clock, cancellationToken);
        var lastHour = await PassageQueries.CountBetweenAsync(db, organization.Id, new PassageFilter(today.AddDays(-1), today, null, null, null), clock, now.AddHours(-1), now, cancellationToken);
        var previous = await PassageQueries.CountBetweenAsync(db, organization.Id, Whole(lastWeek), clock, clock.StartOf(lastWeek).AddDays(-1), clock.SameTimeOn(lastWeek, now), cancellationToken);
        var terminals = await PassageQueries.PositionsAsync(db, organization.Id, filter, clock, cancellationToken);
        var recent = await PassageQueries.RecentAsync(db, organization.Id, filter, clock, RecentPassages, cancellationToken);
        return Results.Ok(new LivePassagesDto(organization.Code, today, now, groups.Total.Accepted, groups.Total.Refused, lastHour, previous, groups.Hours, groups.Lines, groups.Sections, groups.Cells, terminals, recent,
            groups.Sources.Where(s => s.Source == JourneySources.Pass).Sum(s => s.Accepted), await PassageQueries.CountBusesAsync(db, organization.Id, filter, clock, cancellationToken)));
    }

    private static async Task<IResult> StatisticsAsync(
        string organizationCode, string? from, string? to, string? line, string? section, string? product, int? fromHour, int? toHour, bool? untilNow, string? source,
        JanusDbContext db, TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var today = clock.ServiceDayOf(now);
        if (!TryDay(from, today, out var first) || !TryDay(to, today, out var last) || first > last)
            return Results.BadRequest(new { error = "invalid_period", message = "from and to must be service days yyyy-MM-dd, from not after to." });
        if (last.DayNumber - first.DayNumber >= MaxDays)
            return Results.BadRequest(new { error = "period_too_long", message = $"A period has at most {MaxDays} days." });
        if (!TryCode(line, out var lineCode))
            return Results.BadRequest(new { error = "invalid_line_code", message = "Invalid line code." });
        if (!TryCode(section, out var sectionCode) || (sectionCode is not null && lineCode is null))
            return Results.BadRequest(new { error = "invalid_section_code", message = "A section is given with its line." });
        if (!TryCode(product, out var productCode))
            return Results.BadRequest(new { error = "invalid_product_code", message = "Invalid product code." });

        if (!string.IsNullOrWhiteSpace(source) && !JourneySources.All.Contains(source))
            return Results.BadRequest(new { error = "invalid_source", message = $"source must be one of {string.Join(", ", JourneySources.All)}." });
        if (!TryHours(fromHour, toHour, clock, out var hours))
            return Results.BadRequest(new { error = "invalid_hours", message = "fromHour and toHour go together: hours 0 to 23, in the order of the service day." });

        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        var filter = new PassageFilter(first, last, lineCode, sectionCode, productCode, hours, untilNow == true ? clock.SameTimeOn(last, now) : null, string.IsNullOrWhiteSpace(source) ? null : source);
        var groups = await PassageQueries.GroupAsync(db, organization.Id, filter, clock, cancellationToken);
        var holders = (await PassageQueries.CountHoldersAsync(db, organization.Id, filter, clock, cancellationToken)).ToDictionary(h => h.Source, h => h.Count, StringComparer.Ordinal);
        var coverage = await PassageQueries.CoverageAsync(db, organization.Id, filter, clock, cancellationToken);
        return Results.Ok(new PassageStatisticsDto(organization.Code, first, last, lineCode, sectionCode, productCode, hours?.From, hours?.To,
            groups.Total.Accepted, groups.Total.Refused, holders.GetValueOrDefault(JourneySources.Card), groups.Days, groups.Hours, groups.WeekHours, groups.Lines, groups.Sections, groups.Products, groups.Refusals, groups.Cells,
            [.. groups.Sources.Select(s => new SourcePassages(s.Source, s.Accepted, s.Refused, holders.GetValueOrDefault(s.Source)))], coverage));
    }

    private static PassageFilter Whole(DateOnly day) => new(day, day, null, null, null);

    private static bool TryDay(string? text, DateOnly fallback, out DateOnly day)
    {
        day = fallback;
        return string.IsNullOrWhiteSpace(text) || ReferentialTransaction.TryParseDay(text, out day);
    }

    private static bool TryHours(int? from, int? to, ServiceDayClock clock, out HourRange? hours)
    {
        hours = null;
        if (from is null && to is null)
            return true;
        if (from is not (>= 0 and <= 23) || to is not (>= 0 and <= 23) || Rank(from.Value) > Rank(to.Value))
            return false;
        hours = new HourRange(from.Value, to.Value);
        return true;

        int Rank(int hour) => (hour - clock.EndTime.Hours + 24) % 24;
    }

    private static bool TryCode(string? text, out string? code)
    {
        code = string.IsNullOrWhiteSpace(text) ? null : NetworkCodes.Normalize(text);
        return code is null || NetworkCodes.IsValid(code);
    }
}
