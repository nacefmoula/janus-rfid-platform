using System.Security.Claims;
using Janus.Api.Features.Network;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain;
using Janus.Domain.Accounting;
using Janus.Domain.Accounts;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Accounting;

/// <summary>
/// Banque : import des lignes du relevé et rapprochement avec les remises d'espèces et les paiements par carte. Un rapprochement se
/// défait avec un motif, sauf quand son mois est fermé.
/// </summary>
public static class BankEndpoints
{
    /// <summary>Nombre maximal de lignes par import.</summary>
    public const int MaxLines = 500;
    /// <summary>Délai pendant lequel une ligne de banque est proposée pour un règlement, en jours.</summary>
    public const int SuggestionDays = 7;

    /// <summary>Enregistre les routes.</summary>
    public static IEndpointRouteBuilder MapBankEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var read = endpoints.MapGroup("/api/organizations/{organizationCode}/accounting")
            .RequireAuthorization(AccountPermissions.AccountingRead).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        read.MapGet("/bank-lines", ListAsync);
        read.MapGet("/months/{month}/reconciliation", ReconciliationAsync);
        var manage = endpoints.MapGroup("/api/organizations/{organizationCode}/accounting")
            .RequireAuthorization(AccountPermissions.AccountingManage).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        manage.MapPost("/bank-lines", ImportAsync);
        manage.MapPost("/bank-matches", MatchAsync);
        manage.MapPost("/bank-matches/{matchId:long}/cancellation", CancelAsync);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(string organizationCode, string? from, string? to, JanusDbContext db, CancellationToken cancellationToken)
    {
        if (!TillReviewEndpoints.TryReadPeriod(from, to, out var first, out var last))
            return TillReviewEndpoints.InvalidPeriod();
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        return Results.Ok(new { from = first, to = last, items = await LinesAsync(db, organization.Id, first, last, cancellationToken) });
    }

    private static async Task<IResult> ImportAsync(
        string organizationCode, BankImportRequest? request, ClaimsPrincipal user, JanusDbContext db, IConfiguration configuration, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (request?.Lines is not { Count: > 0 and <= MaxLines } drafts)
            return Results.BadRequest(new { error = "invalid_lines", message = $"lines must hold 1 to {MaxLines} bank lines." });
        var lines = new List<BankLine>(drafts.Count);
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime).AddDays(1);
        for (var i = 0; i < drafts.Count; i++)
        {
            var draft = drafts[i];
            if (draft is null || !ReferentialTransaction.TryParseDay(draft.Day, out var day) || day > today || day.Year < 2000
                || !ShortText.TryRead(draft.Label, BankLine.LabelMaxLength, out var label) || label is null
                || !ShortText.TryRead(draft.Reference, BankLine.ReferenceMaxLength, out var reference) || reference is null
                || draft.AmountMillimes is not { } amount || amount == 0 || Math.Abs((decimal)amount) > AccountingRules.MaxMillimes)
                return Results.BadRequest(new { error = "invalid_line", message = "A line needs a day, a label, a reference and an amount.", line = i + 1 });
            lines.Add(new BankLine { Day = day, Label = label, Reference = reference, AmountMillimes = amount, ImportedBy = ReferentialTransaction.ActorOf(user) });
        }
        if (lines.Select(l => l.Reference).Distinct(StringComparer.Ordinal).Count() != lines.Count)
            return Results.BadRequest(new { error = "duplicate_reference", message = "Two lines of this file have the same reference." });
        return await ReferentialTransaction.RunAsync(db, configuration, organizationCode, async organization =>
        {
            var references = lines.Select(l => l.Reference).ToArray();
            var known = await db.BankLines.AsNoTracking().Where(l => l.OrganizationId == organization.Id && references.Contains(l.Reference)).ToDictionaryAsync(l => l.Reference, StringComparer.Ordinal, cancellationToken);
            // Même référence, autre montant ou autre jour : le relevé a changé, l'import entier est refusé.
            if (lines.FirstOrDefault(l => known.TryGetValue(l.Reference, out var k) && (k.AmountMillimes != l.AmountMillimes || k.Day != l.Day)) is { } changed)
                return Results.Conflict(new { error = "bank_line_changed", message = "A known reference comes back with another amount or day.", reference = changed.Reference });
            var now = timeProvider.GetUtcNow();
            var added = lines.Where(l => !known.ContainsKey(l.Reference)).ToList();
            foreach (var line in added)
            {
                line.OrganizationId = organization.Id;
                line.ImportedAt = now;
            }
            db.BankLines.AddRange(added);
            await db.SaveChangesAsync(cancellationToken);
            return Results.Ok(new BankImportResult(added.Count, lines.Count - added.Count));
        }, cancellationToken);
    }

    private static async Task<IResult> MatchAsync(
        string organizationCode, BankMatchRequest? request, ClaimsPrincipal user, JanusDbContext db, IConfiguration configuration, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (request?.BankLineId is not { } lineId)
            return Results.BadRequest(new { error = "invalid_bank_line", message = "bankLineId is required." });
        DateOnly? cardDay = ReferentialTransaction.TryParseDay(request.CardDay, out var parsed) ? parsed : null;
        var complete = request.Kind switch
        {
            BankMatchKinds.Deposit => request.DepositId is not null && request.CardDay is null,
            BankMatchKinds.Cards => cardDay is not null && request.DepositId is null,
            BankMatchKinds.Other => request.DepositId is null && request.CardDay is null,
            _ => false
        };
        if (!complete)
            return Results.BadRequest(new { error = "invalid_match", message = "A match is a DEPOSIT with depositId, CARDS with cardDay, or OTHER with a note." });
        if (!ShortText.TryRead(request.Note, AccountingRules.NoteMaxLength, out var note))
            return Results.BadRequest(new { error = "invalid_note", message = $"note has at most {AccountingRules.NoteMaxLength} characters." });
        return await ReferentialTransaction.RunAsync(db, configuration, organizationCode, async organization =>
        {
            var line = await db.BankLines.AsNoTracking().SingleOrDefaultAsync(l => l.Id == lineId && l.OrganizationId == organization.Id, cancellationToken);
            if (line is null)
                return Results.NotFound(new { error = "bank_line_not_found" });
            if (await db.BankMatches.AnyAsync(m => m.OrganizationId == organization.Id && m.CancelledAt == null
                    && (m.BankLineId == lineId || (request.DepositId != null && m.DepositId == request.DepositId) || (cardDay != null && m.CardDay == cardDay)), cancellationToken))
                return Results.Conflict(new { error = "already_matched", message = "This bank line or this settlement is already matched." });

            long expected;
            if (request.Kind == BankMatchKinds.Deposit)
            {
                var amount = await db.BankDeposits.Where(d => d.Id == request.DepositId && d.OrganizationId == organization.Id).Select(d => (long?)d.AmountMillimes).SingleOrDefaultAsync(cancellationToken);
                if (amount is null)
                    return Results.NotFound(new { error = "deposit_not_found" });
                expected = amount.Value;
            }
            else if (request.Kind == BankMatchKinds.Cards)
            {
                var tills = await db.TillClosings.AsNoTracking().Where(c => c.OrganizationId == organization.Id && c.ServiceDay == cardDay)
                    .Select(c => new { c.CountedCardMillimes, Reviewed = db.TillReviews.Any(r => r.ClosingId == c.Id) }).ToListAsync(cancellationToken);
                if (tills.Any(t => !t.Reviewed))
                    return Results.Conflict(new { error = "till_not_reviewed", message = "Every till of this day must be reviewed first." });
                expected = tills.Sum(t => t.CountedCardMillimes);
                if (expected == 0)
                    return Results.Conflict(new { error = "no_card_payment", message = "No card payment was taken on this day." });
            }
            else
                expected = line.AmountMillimes;
            if (note is null && (request.Kind == BankMatchKinds.Other || expected != line.AmountMillimes))
                return Results.BadRequest(new { error = "note_required", message = "A difference needs an explanation." });

            var match = new BankMatch
            {
                OrganizationId = organization.Id, BankLineId = lineId, Kind = request.Kind!, DepositId = request.DepositId, CardDay = cardDay, ExpectedMillimes = expected, Note = note,
                MatchedBy = ReferentialTransaction.ActorOf(user), MatchedAt = timeProvider.GetUtcNow()
            };
            db.BankMatches.Add(match);
            await db.SaveChangesAsync(cancellationToken);
            return Results.Json(new BankMatchView(match.Id, match.Kind, match.DepositId, match.CardDay, expected, note, match.MatchedBy, match.MatchedAt), statusCode: StatusCodes.Status201Created);
        }, cancellationToken);
    }

    private static async Task<IResult> CancelAsync(
        string organizationCode, long matchId, CancelRequest? request, ClaimsPrincipal user, JanusDbContext db, IConfiguration configuration, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (ReferentialTransaction.NormalizeReason(request?.Reason) is not { } reason)
            return ReferentialTransaction.InvalidReason();
        return await ReferentialTransaction.RunAsync(db, configuration, organizationCode, async organization =>
        {
            var match = await db.BankMatches.SingleOrDefaultAsync(m => m.Id == matchId && m.OrganizationId == organization.Id, cancellationToken);
            if (match is null)
                return Results.NotFound(new { error = "match_not_found" });
            if (match.CancelledAt is not null)
                return Results.Conflict(new { error = "match_already_cancelled", message = "This match was already cancelled." });
            // Un rapprochement compté dans un mois fermé est dans ses écritures : il ne se défait plus.
            var day = await db.BankLines.Where(l => l.Id == match.BankLineId).Select(l => l.Day).SingleAsync(cancellationToken);
            if (await db.AccountingMonths.AnyAsync(m => m.OrganizationId == organization.Id && m.ClosedAt >= match.MatchedAt && day < m.Month.AddMonths(1), cancellationToken))
                return Results.Conflict(new { error = "month_closed", message = "The month of this match is closed." });
            match.CancelledAt = timeProvider.GetUtcNow();
            match.CancelledBy = ReferentialTransaction.ActorOf(user);
            match.CancelReason = reason;
            await db.SaveChangesAsync(cancellationToken);
            return Results.Ok(new { match.Id, match.CancelledAt, match.CancelledBy, reason });
        }, cancellationToken);
    }

    private static Task<IResult> ReconciliationAsync(string organizationCode, string month, JanusDbContext db, CancellationToken cancellationToken) =>
        MonthEndpoints.WithMonthAsync(organizationCode, month, db, async window =>
        {
            var tills = await AccountingStore.TillsAsync(db, window.OrganizationId, window.Month, window.End, cancellationToken);
            var ownSales = db.Sales.AsNoTracking().Where(s => s.OrganizationId == window.OrganizationId && s.ServiceDay >= window.Month && s.ServiceDay <= window.End);
            var passes = AccountingStore.CounterPasses(db, window.OrganizationId, window.Month, window.End);
            var signedDays = await ownSales.GroupBy(s => s.ServiceDay).Select(g => new { Day = g.Key, Amount = g.Sum(s => (long)s.AmountMillimes) }).ToListAsync(cancellationToken);
            var passDays = await passes.GroupBy(p => p.ServiceDay).Select(g => new { Day = g.Key, Amount = g.Sum(p => p.AmountMillimes) }).ToListAsync(cancellationToken);
            var sales = signedDays.Concat(passDays).GroupBy(d => d.Day).ToDictionary(g => g.Key, g => g.Sum(d => d.Amount));
            var signedOpen = await AccountingStore.NotCovered(db, ownSales).Select(s => new { s.ServiceDay, s.CounterId }).Distinct().ToListAsync(cancellationToken);
            var passesOpen = await passes.Where(p => !p.Counted).Select(p => new { p.ServiceDay, p.CounterId }).Distinct().ToListAsync(cancellationToken);
            var notClosed = signedOpen.Union(passesOpen).GroupBy(s => s.ServiceDay).ToDictionary(g => g.Key, g => g.Count());
            var deposits = await (from x in db.BankDepositTills.AsNoTracking()
                                  join c in db.TillClosings.AsNoTracking() on x.ClosingId equals c.Id
                                  where x.OrganizationId == window.OrganizationId && c.ServiceDay >= window.Month && c.ServiceDay <= window.End
                                  select new { x.ClosingId, x.DepositId }).ToDictionaryAsync(x => x.ClosingId, x => x.DepositId, cancellationToken);
            var depositIds = deposits.Values.Distinct().ToArray();
            var matches = await (from m in db.BankMatches.AsNoTracking()
                                 where m.OrganizationId == window.OrganizationId && m.CancelledAt == null
                                       && ((m.DepositId != null && depositIds.Contains(m.DepositId.Value)) || (m.CardDay >= window.Month && m.CardDay <= window.End))
                                 join l in db.BankLines.AsNoTracking() on m.BankLineId equals l.Id
                                 select new { m.DepositId, m.CardDay, m.ExpectedMillimes, l.AmountMillimes }).ToListAsync(cancellationToken);
            var byDeposit = matches.Where(m => m.DepositId is not null).ToDictionary(m => m.DepositId!.Value);
            var byCardDay = matches.Where(m => m.CardDay is not null).ToDictionary(m => m.CardDay!.Value);

            var days = new List<ReconciliationDay>();
            foreach (var day in sales.Keys.Union(tills.Select(t => t.Closing.ServiceDay)).Order())
            {
                var own = tills.Where(t => t.Closing.ServiceDay == day).ToList();
                var banked = own.Where(t => deposits.TryGetValue(t.Closing.Id, out var id) && byDeposit.ContainsKey(id)).Sum(t => t.ToDepositMillimes);
                // Une remise porte plusieurs journées : sa différence est montrée sur la dernière.
                var gap = byDeposit.Where(d => tills.Where(t => deposits.GetValueOrDefault(t.Closing.Id) == d.Key).Max(t => t.Closing.ServiceDay) == day).Sum(d => d.Value.AmountMillimes - d.Value.ExpectedMillimes);
                var card = byCardDay.GetValueOrDefault(day);
                days.Add(new ReconciliationDay(day, sales.GetValueOrDefault(day), own.Sum(t => t.ToDepositMillimes + t.Closing.CountedCardMillimes),
                    banked + gap + (card?.AmountMillimes ?? 0), banked + (card?.ExpectedMillimes ?? 0), own.Count(t => t.Review is null), notClosed.GetValueOrDefault(day)));
            }

            var unmatched = await LinesAsync(db, window.OrganizationId, window.Month, window.End.AddDays(SuggestionDays), cancellationToken, onlyUnmatched: true);
            var expected = await ExpectedAsync(db, window, tills, byCardDay.Keys, cancellationToken);
            var free = unmatched.ToList();
            var settlements = new List<ExpectedSettlement>();
            foreach (var e in expected.OrderBy(e => e.Day))
            {
                var line = free.Where(l => l.AmountMillimes == e.ExpectedMillimes && l.Day >= e.Day && l.Day.DayNumber - e.Day.DayNumber <= SuggestionDays).MinBy(l => l.Day);
                if (line is not null)
                    free.Remove(line);
                settlements.Add(e with { SuggestedBankLineId = line?.Id });
            }
            return Results.Ok(new ReconciliationView(window.Code, days, settlements, unmatched));
        }, cancellationToken);

    /// <summary>Remises et paiements par carte du mois qui n'ont pas encore de ligne de banque.</summary>
    private static async Task<List<ExpectedSettlement>> ExpectedAsync(
        JanusDbContext db, MonthWindow window, List<AccountantTill> tills, IReadOnlyCollection<DateOnly> matchedCardDays, CancellationToken cancellationToken)
    {
        var expected = await db.BankDeposits.AsNoTracking()
            .Where(d => d.OrganizationId == window.OrganizationId && d.Day >= window.Month && d.Day <= window.End && !db.BankMatches.Any(m => m.DepositId == d.Id && m.CancelledAt == null))
            .Select(d => new ExpectedSettlement(BankMatchKinds.Deposit, d.Id, null, d.Reference, d.Day, d.AmountMillimes, null)).ToListAsync(cancellationToken);
        expected.AddRange(tills.GroupBy(t => t.Closing.ServiceDay)
            .Where(g => !matchedCardDays.Contains(g.Key) && g.All(t => t.Review is not null) && g.Sum(t => t.Closing.CountedCardMillimes) > 0)
            .Select(g => new ExpectedSettlement(BankMatchKinds.Cards, null, g.Key, null, g.Key, g.Sum(t => t.Closing.CountedCardMillimes), null)));
        return expected;
    }

    private static async Task<List<BankLineView>> LinesAsync(JanusDbContext db, int organizationId, DateOnly from, DateOnly to, CancellationToken cancellationToken, bool onlyUnmatched = false)
    {
        var rows = await (
            from l in db.BankLines.AsNoTracking()
            where l.OrganizationId == organizationId && l.Day >= @from && l.Day <= to
            join m in db.BankMatches.AsNoTracking().Where(m => m.CancelledAt == null) on l.Id equals m.BankLineId into matches
            from match in matches.DefaultIfEmpty()
            where !onlyUnmatched || match == null
            orderby l.Day, l.Id
            select new { Line = l, Match = match }).ToListAsync(cancellationToken);
        return [.. rows.Select(r => new BankLineView(r.Line.Id, r.Line.Day, r.Line.Label, r.Line.Reference, r.Line.AmountMillimes,
            r.Match is null ? null : new BankMatchView(r.Match.Id, r.Match.Kind, r.Match.DepositId, r.Match.CardDay, r.Match.ExpectedMillimes, r.Match.Note, r.Match.MatchedBy, r.Match.MatchedAt)))];
    }
}
