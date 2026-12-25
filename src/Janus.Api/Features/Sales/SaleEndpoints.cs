using System.Globalization;
using System.Security.Claims;
using Janus.Api.Features.Accounting;
using Janus.Api.Features.Cards;
using Janus.Api.Features.Network;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain;
using Janus.Domain.Accounts;
using Janus.Domain.Cards;
using Janus.Domain.Organizations;
using Janus.Domain.Sales;
using Janus.Domain.Subscriptions;
using Janus.Domain.Validations;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Sales;

/// <summary>
/// Journal des ventes, recette, anomalies de vente et liens carte-porteur (lot 7.2a, décision G14) : administrateur
/// uniquement (la recette est un agrégat financier). Aucune identité : un porteur n'est cité que par son identifiant.
/// Listes du plus récent au plus ancien ; page suivante avec <c>afterId</c> = <c>nextAfterId</c>.
/// </summary>
public static class SaleEndpoints
{
    /// <summary>Taille de page par défaut.</summary>
    public const int DefaultLimit = 50;
    /// <summary>Taille de page maximale.</summary>
    public const int MaxLimit = 200;
    /// <summary>Période maximale d'une recette, en journées.</summary>
    public const int MaxSummaryDays = 366;

    /// <summary>Enregistre les routes.</summary>
    public static IEndpointRouteBuilder MapSaleEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/organizations/{organizationCode}/sales", ListAsync)
            .RequireAuthorization(AccountPermissions.SalesRead)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);
        endpoints.MapGet("/api/organizations/{organizationCode}/sales/summary", SummaryAsync)
            .RequireAuthorization(AccountPermissions.SalesRead)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);
        endpoints.MapGet("/api/organizations/{organizationCode}/sale-anomalies", AnomaliesAsync)
            .RequireAuthorization(AccountPermissions.AnomaliesRead)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);
        endpoints.MapGet("/api/organizations/{organizationCode}/holders/{holderId:long}/cards", HolderCardsAsync)
            .RequireAuthorization(AccountPermissions.HoldersManage)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);
        endpoints.MapGet("/api/cards/{uid}/holder", CardHolderAsync)
            .RequireAuthorization(AccountPermissions.CardsServe)
            .RequireRateLimiting(JanusRateLimitPolicies.Admin);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(string organizationCode, HttpRequest http, JanusDbContext db)
    {
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, http.HttpContext.RequestAborted);
        if (organization is null)
            return error!;
        var query = http.Query;
        var type = query["type"].ToString();
        var counter = query["counter"].ToString().Trim().ToUpperInvariant();
        var cardUid = query["cardUid"].ToString().Trim().ToUpperInvariant();
        if (type.Length > 0 && !SaleTypes.All.Contains(type, StringComparer.Ordinal))
            return Invalid("invalid_type", "type must be one of the sale types.");
        if (counter.Length > JanusSchemaLimits.TerminalCodeMaxLength)
            return Invalid("invalid_counter", "counter is too long.");
        if (cardUid.Length > JanusSchemaLimits.CardUidMaxLength)
            return Invalid("invalid_card_uid", "cardUid is too long.");
        if (!TryReadDay(query, "day", out var day) || !TryReadDay(query, "from", out var from) || !TryReadDay(query, "to", out var to))
            return Invalid("invalid_day", "day, from and to must be service days yyyy-MM-dd.");
        if (!TryPage(query, out var limit, out var afterId, out var pageError))
            return pageError!;

        var sales = db.Sales.AsNoTracking().Where(s => s.OrganizationId == organization.Id);
        if (type.Length > 0)
            sales = sales.Where(s => s.Type == type);
        if (counter.Length > 0)
            sales = sales.Where(s => s.CounterCode == counter);
        if (cardUid.Length > 0)
            sales = sales.Where(s => s.CardUid == cardUid);
        if (day is { } serviceDay)
            sales = sales.Where(s => s.ServiceDay == serviceDay);
        if (from is { } first)
            sales = sales.Where(s => s.ServiceDay >= first);
        if (to is { } last)
            sales = sales.Where(s => s.ServiceDay <= last);
        if (afterId is { } cursor)
            sales = sales.Where(s => s.Id < cursor);

        var items = await sales
            .OrderByDescending(s => s.Id)
            .Take(limit + 1)
            .Select(s => new SaleView(s.Id, s.CounterCode, s.SaleNumber, s.Type, s.SoldAt, s.ServiceDay, s.CardUid, s.HolderId, s.ProofId,
                s.ProfileCode, s.ProfileLastServiceDay, s.CardLastServiceDay, s.ProductCode, s.ContractIndex, s.FirstServiceDay, s.LastServiceDay,
                s.OriginalSaleCounterCode, s.OriginalSaleNumber, s.ReplacedCardUid, s.AmountMillimes, s.GridVersion, s.CardCounter,
                s.CardSealStatus, s.Result, s.LineHash, s.ReceivedAt))
            .ToListAsync(http.HttpContext.RequestAborted);
        var hasMore = items.Count > limit;
        if (hasMore)
            items.RemoveAt(items.Count - 1);
        return Results.Ok(new { items, limit, nextAfterId = hasMore ? items[^1].Id : (long?)null });
    }

    /// <summary>Lit une journée facultative : absente, elle ne filtre rien.</summary>
    private static bool TryReadDay(IQueryCollection query, string name, out DateOnly? day)
    {
        day = null;
        if (query[name].ToString() is not { Length: > 0 } text)
            return true;
        if (!ReferentialTransaction.TryParseDay(text, out var parsed))
            return false;
        day = parsed;
        return true;
    }

    private static async Task<IResult> SummaryAsync(
        string organizationCode, string? from, string? to, bool? untilNow, JanusDbContext db, ServiceDayClock clock, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        if (!ReferentialTransaction.TryParseDay(from, out var first) || !ReferentialTransaction.TryParseDay(to, out var last))
            return Invalid("invalid_period", "from and to (service days yyyy-MM-dd) are required.");
        if (last < first || last.DayNumber - first.DayNumber >= MaxSummaryDays)
            return Invalid("invalid_period", $"from must not be after to, and the period lasts at most {MaxSummaryDays} days.");

        var sales = db.Sales.AsNoTracking().Where(s => s.OrganizationId == organization.Id && s.ServiceDay >= first && s.ServiceDay <= last);
        var passes = db.DigitalPasses.AsNoTracking().Where(p => p.OrganizationId == organization.Id && p.SoldOn >= first && p.SoldOn <= last);
        if (untilNow == true)
        {
            // Une période en cours se compare à une période arrêtée à la même heure, sinon elle paraît toujours en baisse.
            var until = clock.SameTimeOn(last, timeProvider.GetUtcNow()).ToUniversalTime();
            sales = sales.Where(s => s.SoldAt <= until);
            passes = passes.Where(p => p.CreatedAt <= until);
        }
        // Toute vente enregistrée compte dans la recette, avec ou sans anomalie : l'argent a été encaissé (G4).
        // Une seule lecture : les trois regroupements viennent des mêmes lignes et se recoupent toujours.
        var rows = await sales
            .GroupBy(s => new { s.Type, s.ServiceDay, s.CounterCode })
            .Select(g => new { g.Key.Type, g.Key.ServiceDay, g.Key.CounterCode, Count = g.LongCount(), Amount = g.Sum(s => (long)s.AmountMillimes) })
            .ToListAsync(cancellationToken);
        // Titres numériques (ADR-018 et ADR-020) : vendus à un guichet, ou en ligne.
        rows.AddRange(await passes
            .Select(p => new { p.SoldOn, p.AmountMillimes, Counter = db.CounterPassSales.Where(s => s.PassId == p.Id).Select(s => s.CounterCode).FirstOrDefault() ?? AccountingStore.OnlineCounter })
            .GroupBy(p => new { p.SoldOn, p.Counter })
            .Select(g => new { Type = SaleSummaryDto.DigitalPass, ServiceDay = g.Key.SoldOn, CounterCode = g.Key.Counter, Count = g.LongCount(), Amount = g.Sum(p => (long)p.AmountMillimes) })
            .ToListAsync(cancellationToken));
        var lines = SaleTypes.All.Append(SaleSummaryDto.DigitalPass)
            .Select(t => new SaleSummaryLine(t, rows.Where(r => r.Type == t).Sum(r => r.Count), rows.Where(r => r.Type == t).Sum(r => r.Amount)))
            .ToList();
        var days = rows.GroupBy(r => r.ServiceDay).OrderBy(g => g.Key).Select(g => new SaleSummaryDay(g.Key, g.Sum(r => r.Count), g.Sum(r => r.Amount))).ToList();
        var counters = rows.GroupBy(r => r.CounterCode, StringComparer.Ordinal).OrderByDescending(g => g.Sum(r => r.Amount)).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new SaleSummaryCounter(g.Key, g.Sum(r => r.Count), g.Sum(r => r.Amount))).ToList();
        return Results.Ok(new SaleSummaryDto(organization.Code, first, last, lines, lines.Sum(l => l.Count), lines.Sum(l => l.AmountMillimes), days, counters));
    }

    private static async Task<IResult> AnomaliesAsync(string organizationCode, HttpRequest http, JanusDbContext db)
    {
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, http.HttpContext.RequestAborted);
        if (organization is null)
            return error!;
        var type = http.Query["type"].ToString();
        if (type.Length > 0 && !SaleAnomalyTypes.All.Contains(type, StringComparer.Ordinal))
            return Invalid("invalid_type", "type must be one of the sale anomaly types.");
        if (!TryPage(http.Query, out var limit, out var afterId, out var pageError))
            return pageError!;

        var anomalies = db.SaleAnomalies.AsNoTracking().Where(a => a.OrganizationId == organization.Id);
        if (type.Length > 0)
            anomalies = anomalies.Where(a => a.Type == type);
        if (afterId is { } cursor)
            anomalies = anomalies.Where(a => a.Id < cursor);
        var page = await anomalies
            .OrderByDescending(a => a.Id)
            .Take(limit + 1)
            .ToListAsync(http.HttpContext.RequestAborted);
        var counterIds = page.Select(a => a.CounterId).Distinct().ToList();
        var codes = await db.Terminals.AsNoTracking().Where(t => counterIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, t => t.Code, http.HttpContext.RequestAborted);
        var items = page.Select(a => new SaleAnomalyView(a.Id, codes[a.CounterId], a.Type, a.SaleId, a.SaleNumber, a.CardUid, a.Detail, a.DetectedAt)).ToList();
        var hasMore = items.Count > limit;
        if (hasMore)
            items.RemoveAt(items.Count - 1);
        return Results.Ok(new { items, limit, nextAfterId = hasMore ? items[^1].Id : (long?)null });
    }

    private static async Task<IResult> HolderCardsAsync(string organizationCode, long holderId, JanusDbContext db, CancellationToken cancellationToken)
    {
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        if (!await db.Holders.AsNoTracking().AnyAsync(h => h.Id == holderId && h.OrganizationId == organization.Id, cancellationToken))
            return Results.NotFound(new { error = "holder_not_found" });
        var cards = await db.CardHolders.AsNoTracking()
            .Where(l => l.HolderId == holderId && l.OrganizationId == organization.Id)
            .Join(db.Cards, l => l.CardId, c => c.Id, (l, c) => new { c.Id, c.Uid, c.Status, l.HolderId, l.SaleId, l.LinkedAt })
            .OrderBy(x => x.LinkedAt)
            .ToListAsync(cancellationToken);
        int[] ids = [.. cards.Select(c => c.Id)];
        var reasons = await db.CardLossDeclarations.AsNoTracking()
            .Where(d => d.OrganizationId == organization.Id && ids.Contains(d.CardId))
            .ToDictionaryAsync(d => d.CardId, d => new CardLossFact(d.Reason, d.DeclaredAt), cancellationToken);
        var issued = await ReplacementPlans.IssuedAsync(db, organization.Id, [.. cards.Select(c => c.Uid)], cancellationToken);
        // État actuel : le statut de la carte suffit, sans relire son historique.
        string StateOf(int cardId, CardStatus status) => CardBlockRules.StateAt(DateTimeOffset.MaxValue,
            [new CardStatusChange(DateTimeOffset.MinValue, 0, status == CardStatus.Revoked)], reasons.GetValueOrDefault(cardId));
        return Results.Ok(cards.Select(x => new HolderCardView(x.Uid, organization.Code, x.HolderId, x.SaleId, x.LinkedAt,
            StateOf(x.Id, x.Status), issued.GetValueOrDefault(x.Uid)?.CardUid)).ToList());
    }

    private static async Task<IResult> CardHolderAsync(string uid, ClaimsPrincipal user, JanusDbContext db, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(uid) || uid.Length > JanusSchemaLimits.CardUidMaxLength)
            return Invalid("invalid_card_uid", "Invalid card UID.");
        var normalized = ValidationPolicy.NormalizeCardUid(uid);
        var card = await db.Cards.AsNoTracking().VisibleTo(user).Where(c => c.Uid == normalized)
            .Join(db.Organizations, c => c.OrganizationId, o => o.Id, (c, o) => new { c.Id, c.Uid, OrganizationCode = o.Code })
            .SingleOrDefaultAsync(cancellationToken);
        if (card is null)
            return Results.NotFound(new { error = "card_not_found" });
        var link = await db.CardHolders.AsNoTracking().SingleOrDefaultAsync(l => l.CardId == card.Id, cancellationToken);
        return link is null
            ? Results.NotFound(new { error = "card_holder_not_found", message = "This card is anonymous: no holder is linked." })
            : Results.Ok(new CardHolderView(card.Uid, card.OrganizationCode, link.HolderId, link.SaleId, link.LinkedAt));
    }

    private static bool TryPage(IQueryCollection query, out int limit, out long? afterId, out IResult? error)
    {
        limit = DefaultLimit;
        afterId = null;
        error = null;
        if (query["limit"].ToString() is { Length: > 0 } limitText
            && (!int.TryParse(limitText, NumberStyles.None, CultureInfo.InvariantCulture, out limit) || limit < 1 || limit > MaxLimit))
        {
            error = Invalid("invalid_limit", $"limit must be between 1 and {MaxLimit}.");
            return false;
        }
        if (query["afterId"].ToString() is { Length: > 0 } afterText)
        {
            if (!long.TryParse(afterText, NumberStyles.None, CultureInfo.InvariantCulture, out var cursor) || cursor < 1)
            {
                error = Invalid("invalid_after_id", "afterId must be a positive identifier.");
                return false;
            }
            afterId = cursor;
        }
        return true;
    }

    private static IResult Invalid(string error, string message) => Results.BadRequest(new { error, message });
}
