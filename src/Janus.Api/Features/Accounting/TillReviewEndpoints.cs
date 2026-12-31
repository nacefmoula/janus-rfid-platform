using System.Security.Claims;
using Janus.Api.Features.Network;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain;
using Janus.Domain.Accounting;
using Janus.Domain.Accounts;
using Janus.Domain.Terminals;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Accounting;

/// <summary>Caisses vues par le comptable : liste, validation, remise en banque.</summary>
public static class TillReviewEndpoints
{
    /// <summary>Durée maximale d'une lecture, en jours.</summary>
    public const int MaxDays = 62;
    /// <summary>Nombre maximal de caisses dans une remise.</summary>
    public const int MaxTillsPerDeposit = 500;

    /// <summary>Enregistre les routes.</summary>
    public static IEndpointRouteBuilder MapTillReviewEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var read = endpoints.MapGroup("/api/organizations/{organizationCode}/accounting")
            .RequireAuthorization(AccountPermissions.AccountingRead).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        read.MapGet("/tills", ListAsync);
        read.MapGet("/deposits", DepositsAsync);
        var manage = endpoints.MapGroup("/api/organizations/{organizationCode}/accounting")
            .RequireAuthorization(AccountPermissions.AccountingManage).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        manage.MapPost("/tills/{closingId:long}/review", ReviewAsync);
        manage.MapPost("/deposits", DepositAsync);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(string organizationCode, string? from, string? to, JanusDbContext db, CancellationToken cancellationToken)
    {
        if (!TryReadPeriod(from, to, out var first, out var last))
            return InvalidPeriod();
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        var items = await AccountingStore.TillsAsync(db, organization.Id, first, last, cancellationToken);
        // Guichets qui ont vendu sans fermer leur caisse : l'agent n'a pas encore compté.
        var signed = await AccountingStore.NotCovered(db, db.Sales.AsNoTracking().Where(s => s.OrganizationId == organization.Id && s.ServiceDay >= first && s.ServiceDay <= last))
            .GroupBy(s => new { s.ServiceDay, s.CounterId, s.CounterCode }).Select(g => new { g.Key, Sales = g.Count(), Amount = g.Sum(s => (long)s.AmountMillimes) }).ToListAsync(cancellationToken);
        var passes = await AccountingStore.CounterPasses(db, organization.Id, first, last).Where(p => !p.Counted)
            .GroupBy(p => new { p.ServiceDay, p.CounterId, p.CounterCode }).Select(g => new { g.Key, Sales = g.Count(), Amount = g.Sum(p => p.AmountMillimes) }).ToListAsync(cancellationToken);
        var labels = await db.Terminals.AsNoTracking().Where(t => t.OrganizationId == organization.Id && t.EquipmentType == EquipmentTypes.Counter).ToDictionaryAsync(t => t.Id, t => t.Label, cancellationToken);
        var notClosed = signed.Concat(passes).GroupBy(g => g.Key)
            .Select(g => new { g.Key.ServiceDay, g.Key.CounterCode, CounterLabel = labels.GetValueOrDefault(g.Key.CounterId), Sales = g.Sum(x => x.Sales), AmountMillimes = g.Sum(x => x.Amount) })
            .OrderBy(g => g.ServiceDay).ThenBy(g => g.CounterCode, StringComparer.Ordinal).ToList();
        return Results.Ok(new { from = first, to = last, items, notClosed });
    }

    private static async Task<IResult> ReviewAsync(
        string organizationCode, long closingId, TillReviewRequest? request, ClaimsPrincipal user, JanusDbContext db, IConfiguration configuration, TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (request?.RecountedCashMillimes is < 0 or > AccountingRules.MaxMillimes)
            return Results.BadRequest(new { error = "invalid_recount", message = "recountedCashMillimes must be zero or more." });
        if (!ShortText.TryRead(request?.Note, AccountingRules.NoteMaxLength, out var note))
            return Results.BadRequest(new { error = "invalid_note", message = $"note has at most {AccountingRules.NoteMaxLength} characters." });
        return await ReferentialTransaction.RunAsync(db, configuration, organizationCode, async organization =>
        {
            var closing = await db.TillClosings.AsNoTracking().SingleOrDefaultAsync(c => c.Id == closingId && c.OrganizationId == organization.Id, cancellationToken);
            if (closing is null)
                return Results.NotFound(new { error = "till_not_found" });
            if (await db.TillReviews.AnyAsync(r => r.ClosingId == closingId, cancellationToken))
                return Results.Conflict(new { error = "till_already_reviewed", message = "This till was already reviewed." });
            var cashGap = (request?.RecountedCashMillimes ?? closing.CountedCashMillimes) - closing.ExpectedCashMillimes;
            if (note is null && (cashGap != 0 || closing.CountedCardMillimes != closing.ExpectedCardMillimes))
                return Results.BadRequest(new { error = "note_required", message = "A difference needs an explanation." });
            var review = new TillReview
            {
                OrganizationId = organization.Id, ClosingId = closingId, RecountedCashMillimes = request?.RecountedCashMillimes, Note = note,
                ReviewedBy = ReferentialTransaction.ActorOf(user), ReviewedAt = timeProvider.GetUtcNow()
            };
            db.TillReviews.Add(review);
            await db.SaveChangesAsync(cancellationToken);
            return Results.Json(new TillReviewView(review.RecountedCashMillimes, note, review.ReviewedBy, review.ReviewedAt), statusCode: StatusCodes.Status201Created);
        }, cancellationToken);
    }

    private static async Task<IResult> DepositsAsync(string organizationCode, string? from, string? to, JanusDbContext db, CancellationToken cancellationToken)
    {
        if (!TryReadPeriod(from, to, out var first, out var last))
            return InvalidPeriod();
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        var items = await Views(db, db.BankDeposits.AsNoTracking().Where(d => d.OrganizationId == organization.Id && d.Day >= first && d.Day <= last)
            .OrderByDescending(d => d.Day).ThenByDescending(d => d.Id)).ToListAsync(cancellationToken);
        return Results.Ok(new { from = first, to = last, items });
    }

    private static async Task<IResult> DepositAsync(
        string organizationCode, DepositRequest? request, ClaimsPrincipal user, JanusDbContext db, IConfiguration configuration, TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (request is null || request.RequestId == Guid.Empty)
            return Results.BadRequest(new { error = "invalid_request_id", message = "A client-generated requestId (UUID) is required." });
        if (!ShortText.TryRead(request.Reference, BankDeposit.ReferenceMaxLength, out var reference) || reference is null)
            return Results.BadRequest(new { error = "invalid_reference", message = $"reference (1 to {BankDeposit.ReferenceMaxLength} characters) is required." });
        if (!ReferentialTransaction.TryParseDay(request.Day, out var day))
            return Results.BadRequest(new { error = "invalid_day", message = "day must be yyyy-MM-dd." });
        if (request.ClosingIds is not { Count: > 0 and <= MaxTillsPerDeposit } || request.ClosingIds.Distinct().Count() != request.ClosingIds.Count)
            return Results.BadRequest(new { error = "invalid_tills", message = $"closingIds must hold 1 to {MaxTillsPerDeposit} different tills." });
        return await ReferentialTransaction.RunAsync(db, configuration, organizationCode, async organization =>
        {
            var known = await db.BankDeposits.AsNoTracking().Where(d => d.OrganizationId == organization.Id && (d.RequestId == request.RequestId || d.Reference == reference))
                .Select(d => new { d.Id, d.RequestId }).ToListAsync(cancellationToken);
            if (known.SingleOrDefault(d => d.RequestId == request.RequestId) is { } replay)
                return Results.Ok(await Views(db, db.BankDeposits.AsNoTracking().Where(d => d.Id == replay.Id)).SingleAsync(cancellationToken));
            if (known.Count > 0)
                return Results.Conflict(new { error = "reference_already_used", message = "Another deposit already has this reference." });

            var ids = request.ClosingIds.ToArray();
            var tills = await (from c in db.TillClosings.AsNoTracking()
                               where c.OrganizationId == organization.Id && ids.Contains(c.Id)
                               join r in db.TillReviews.AsNoTracking() on c.Id equals r.ClosingId into reviews
                               from review in reviews.DefaultIfEmpty()
                               select new
                               {
                                   c.Id, c.ServiceDay, Reviewed = review != null, Cash = (review.RecountedCashMillimes ?? c.CountedCashMillimes) - c.FloatMillimes,
                                   Deposited = db.BankDepositTills.Any(x => x.ClosingId == c.Id)
                               }).ToListAsync(cancellationToken);
            if (tills.Count != ids.Length)
                return Results.NotFound(new { error = "till_not_found" });
            if (tills.Any(t => !t.Reviewed))
                return Results.Conflict(new { error = "till_not_reviewed", message = "Every till of a deposit must be reviewed first." });
            if (tills.Any(t => t.Deposited))
                return Results.Conflict(new { error = "till_already_deposited", message = "A till of this list is already in a deposit." });
            if (tills.Any(t => t.ServiceDay > day))
                return Results.BadRequest(new { error = "invalid_day", message = "A deposit cannot precede the tills it holds." });
            // Une caisse où il reste moins que le fond n'a rien à remettre.
            var amount = tills.Sum(t => Math.Max(0, t.Cash));
            if (amount == 0)
                return Results.Conflict(new { error = "nothing_to_deposit", message = "These tills hold no cash to deposit." });
            var deposit = new BankDeposit
            {
                OrganizationId = organization.Id, RequestId = request.RequestId, Reference = reference, Day = day, AmountMillimes = amount,
                CreatedBy = ReferentialTransaction.ActorOf(user), CreatedAt = timeProvider.GetUtcNow()
            };
            db.BankDeposits.Add(deposit);
            await db.SaveChangesAsync(cancellationToken);
            db.BankDepositTills.AddRange(ids.Select(id => new BankDepositTill { ClosingId = id, DepositId = deposit.Id, OrganizationId = organization.Id }));
            await db.SaveChangesAsync(cancellationToken);
            return Results.Json(new DepositView(deposit.Id, reference, day, amount, ids.Length, deposit.CreatedBy, deposit.CreatedAt, null), statusCode: StatusCodes.Status201Created);
        }, cancellationToken);
    }

    private static IQueryable<DepositView> Views(JanusDbContext db, IQueryable<BankDeposit> deposits) => deposits.Select(d => new DepositView(
        d.Id, d.Reference, d.Day, d.AmountMillimes, db.BankDepositTills.Count(t => t.DepositId == d.Id), d.CreatedBy, d.CreatedAt,
        db.BankMatches.Where(m => m.DepositId == d.Id && m.CancelledAt == null).Select(m => (long?)m.Id).SingleOrDefault()));

    /// <summary>Lit une période demandée, bornes comprises, de <see cref="MaxDays"/> jours au plus.</summary>
    internal static bool TryReadPeriod(string? from, string? to, out DateOnly first, out DateOnly last)
    {
        last = default;
        return ReferentialTransaction.TryParseDay(from, out first) && ReferentialTransaction.TryParseDay(to, out last)
               && last >= first && last.DayNumber - first.DayNumber < MaxDays;
    }

    internal static IResult InvalidPeriod() => Results.BadRequest(new { error = "invalid_period", message = $"from and to (yyyy-MM-dd) must cover 1 to {MaxDays} days." });
}
