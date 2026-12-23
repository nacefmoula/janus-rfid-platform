using System.Globalization;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain;
using Janus.Domain.Accounts;
using Janus.Domain.EdgeSync;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.EdgeSync;

/// <summary>Anomalie détectée sur un passage remonté, telle que l'administrateur la consulte.</summary>
/// <param name="Id">Identifiant (curseur de pagination).</param>
/// <param name="OrganizationId">Organisation.</param>
/// <param name="Type">Type (<see cref="EdgeAnomalyTypes"/>).</param>
/// <param name="TerminalId">Borne à l'origine du passage.</param>
/// <param name="CardUid">Carte concernée.</param>
/// <param name="EventId">Événement concerné.</param>
/// <param name="EdgePassageId">Passage concerné.</param>
/// <param name="Detail">Détail lisible (motif de l'ajustement, compteurs, montants).</param>
/// <param name="DetectedAt">Détection.</param>
public sealed record EdgeAnomalyDto(
    long Id, int OrganizationId, string Type, string TerminalId, string? CardUid, Guid? EventId, long? EdgePassageId, string? Detail, DateTimeOffset DetectedAt);

/// <summary>
/// Consultation des anomalies des passages remontés (lot 6A.2, décision S10) : administrateur uniquement
/// (elles portent des soldes). Du plus récent au plus ancien ; page suivante avec <c>afterId</c> = <c>nextAfterId</c>.
/// </summary>
public static class EdgeAnomalyEndpoints
{
    /// <summary>Taille de page par défaut.</summary>
    public const int DefaultLimit = 50;
    /// <summary>Taille de page maximale.</summary>
    public const int MaxLimit = 200;

    /// <summary>Enregistre la route.</summary>
    public static IEndpointRouteBuilder MapEdgeAnomalyEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/edge-anomalies", ListAsync)
            .RequireAuthorization(AccountPermissions.AnomaliesRead)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(HttpRequest http, JanusDbContext db)
    {
        var query = http.Query;
        var type = query["type"].ToString();
        var cardUid = query["cardUid"].ToString().Trim().ToUpperInvariant();
        var terminal = query["terminal"].ToString().Trim();
        if (type.Length > 0 && !EdgeAnomalyTypes.All.Contains(type, StringComparer.Ordinal))
            return Invalid("invalid_type", "type must be one of the edge anomaly types.");
        if (cardUid.Length > JanusSchemaLimits.CardUidMaxLength)
            return Invalid("invalid_card_uid", "cardUid is too long.");
        if (terminal.Length > JanusSchemaLimits.TerminalCodeMaxLength)
            return Invalid("invalid_terminal", "terminal is too long.");
        if (!TryInt(query["limit"], DefaultLimit, out var limit) || limit < 1 || limit > MaxLimit)
            return Invalid("invalid_limit", $"limit must be between 1 and {MaxLimit}.");
        if (!TryLong(query["afterId"], out var afterId) || afterId is < 1)
            return Invalid("invalid_after_id", "afterId must be a positive identifier.");
        if (!TryDate(query["from"], out var from) || !TryDate(query["to"], out var to))
            return Invalid("invalid_period", "from and to must be ISO 8601 date-times.");
        if (from > to)
            return Invalid("invalid_period", "from must not be after to.");

        var anomalies = db.EdgeAnomalies.AsNoTracking().VisibleTo(http.HttpContext.User);
        if (type.Length > 0)
            anomalies = anomalies.Where(a => a.Type == type);
        if (cardUid.Length > 0)
            anomalies = anomalies.Where(a => a.CardUid == cardUid);
        if (terminal.Length > 0)
            anomalies = anomalies.Where(a => a.TerminalId == terminal);
        if (from is { } since)
            anomalies = anomalies.Where(a => a.DetectedAt >= since);
        if (to is { } until)
            anomalies = anomalies.Where(a => a.DetectedAt <= until);
        if (afterId is { } cursor)
            anomalies = anomalies.Where(a => a.Id < cursor);

        var items = await anomalies
            .OrderByDescending(a => a.Id)
            .Take(limit + 1)
            .Select(a => new EdgeAnomalyDto(a.Id, a.OrganizationId, a.Type, a.TerminalId, a.CardUid, a.EventId, a.EdgePassageId, a.Detail, a.DetectedAt))
            .ToListAsync(http.HttpContext.RequestAborted);
        var hasMore = items.Count > limit;
        if (hasMore)
            items.RemoveAt(items.Count - 1);
        return Results.Ok(new { items, limit, nextAfterId = hasMore ? items[^1].Id : (long?)null });
    }

    private static IResult Invalid(string error, string message) => Results.BadRequest(new { error, message });

    private static bool TryInt(string? value, int fallback, out int result)
    {
        if (string.IsNullOrEmpty(value))
        {
            result = fallback;
            return true;
        }
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result);
    }

    private static bool TryLong(string? value, out long? result)
    {
        result = null;
        if (string.IsNullOrEmpty(value))
            return true;
        if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
            return false;
        result = parsed;
        return true;
    }

    private static bool TryDate(string? value, out DateTimeOffset? result)
    {
        result = null;
        if (string.IsNullOrEmpty(value))
            return true;
        if (!DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
            return false;
        result = parsed.ToUniversalTime();
        return true;
    }
}
