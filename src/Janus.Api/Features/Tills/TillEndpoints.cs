using System.Security.Claims;
using Janus.Api.Features.Network;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain;
using Janus.Domain.Accounting;
using Janus.Domain.Accounts;
using Janus.Domain.Organizations;
using Janus.Domain.Subscriptions;
using Janus.Domain.Terminals;
using Janus.Domain.Tills;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Tills;

/// <summary>
/// Caisse d'un guichet : fond, moyens d'encaissement, fermeture. L'agent compte sans connaître le montant attendu ; le serveur le
/// calcule des ventes signées reçues, l'enregistre avec le comptage, et l'écart ne peut plus être changé. Les fermetures d'un guichet
/// se suivent sur ses numéros de vente, sans trou ni recouvrement.
/// </summary>
public static class TillEndpoints
{
    /// <summary>Première clé du verrou d'une caisse ; la seconde est l'identifiant du guichet.</summary>
    private const int TillLockKey = 20261222;

    /// <summary>Enregistre les routes.</summary>
    public static IEndpointRouteBuilder MapTillEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/organizations/{organizationCode}/counters/{counterCode}/till")
            .RequireAuthorization(AccountPermissions.CounterOperate).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        group.MapGet("", StateAsync);
        group.MapPost("/openings", OpenAsync);
        group.MapPost("/payments", PayAsync);
        group.MapPost("/closings", CloseAsync);
        return endpoints;
    }

    private static async Task<IResult> StateAsync(string organizationCode, string counterCode, ClaimsPrincipal user, JanusDbContext db, CancellationToken cancellationToken)
    {
        var (counter, error) = await FindCounterAsync(organizationCode, counterCode, user, db, cancellationToken);
        return counter is null ? error! : Results.Ok(await ReadStateAsync(db, counter, cancellationToken));
    }

    private static async Task<IResult> OpenAsync(
        string organizationCode, string counterCode, TillOpenRequest? request, ClaimsPrincipal user, JanusDbContext db, IConfiguration configuration,
        TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        if (request is null || request.RequestId == Guid.Empty)
            return InvalidRequestId();
        if (request.FloatMillimes is not { } amount || amount is < 0 or > AccountingRules.MaxMillimes)
            return Results.BadRequest(new { error = "invalid_float", message = "floatMillimes must be zero or more." });
        var (counter, error) = await FindCounterAsync(organizationCode, counterCode, user, db, cancellationToken);
        if (counter is null)
            return error!;
        if (!counter.Active)
            return Revoked();
        return await ReferentialTransaction.RunAsync(db, configuration, organizationCode, async organization =>
        {
            await LockAsync(db, counter.Id, cancellationToken);
            var replay = await db.TillOpenings.AsNoTracking().SingleOrDefaultAsync(o => o.CounterId == counter.Id && o.RequestId == request.RequestId, cancellationToken);
            if (replay is not null)
                return replay.FloatMillimes == amount ? Results.Ok(await ReadStateAsync(db, counter, cancellationToken)) : RequestConflict();
            if (await OpenTillAsync(db, counter.Id, cancellationToken) is not null)
                return Results.Conflict(new { error = "till_already_open", message = "This till is already open. Close it first." });
            var now = timeProvider.GetUtcNow();
            db.TillOpenings.Add(new TillOpening
            {
                OrganizationId = organization.Id, CounterId = counter.Id, RequestId = request.RequestId, ServiceDay = clock.ServiceDayOf(now), FloatMillimes = amount,
                OpenedBy = ReferentialTransaction.ActorOf(user), OpenedAt = now
            });
            await db.SaveChangesAsync(cancellationToken);
            return Results.Json(await ReadStateAsync(db, counter, cancellationToken), statusCode: StatusCodes.Status201Created);
        }, cancellationToken, serializeOrganization: false);
    }

    private static async Task<IResult> PayAsync(
        string organizationCode, string counterCode, SalePaymentRequest? request, ClaimsPrincipal user, JanusDbContext db, IConfiguration configuration,
        TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (request?.SaleNumber is not >= 1)
            return Results.BadRequest(new { error = "invalid_sale_number", message = "saleNumber is the number given by the counter." });
        if (!PaymentMethods.All.Contains(request.Method, StringComparer.Ordinal))
            return Results.BadRequest(new { error = "invalid_method", message = $"method must be one of: {string.Join(", ", PaymentMethods.All)}." });
        var (counter, error) = await FindCounterAsync(organizationCode, counterCode, user, db, cancellationToken);
        if (counter is null)
            return error!;
        var number = request.SaleNumber.Value;
        return await ReferentialTransaction.RunAsync(db, configuration, organizationCode, async organization =>
        {
            // Même verrou que la fermeture : un moyen ne peut pas arriver au milieu du calcul du montant attendu.
            await LockAsync(db, counter.Id, cancellationToken);
            var existing = await db.SalePayments.AsNoTracking().Where(p => p.CounterId == counter.Id && p.SaleNumber == number).Select(p => p.Method).SingleOrDefaultAsync(cancellationToken);
            if (existing is not null)
                return existing == request.Method ? Results.Ok(request) : Results.Conflict(new { error = "payment_already_recorded", message = "This sale already has another payment method." });
            if (await LastCoveredAsync(db, counter.Id, cancellationToken) >= number)
                return Results.Conflict(new { error = "till_closed", message = "The till that covers this sale is closed." });
            db.SalePayments.Add(new SalePayment
            {
                OrganizationId = organization.Id, CounterId = counter.Id, SaleNumber = number, Method = request.Method!,
                RecordedBy = ReferentialTransaction.ActorOf(user), RecordedAt = timeProvider.GetUtcNow()
            });
            await db.SaveChangesAsync(cancellationToken);
            return Results.Json(request, statusCode: StatusCodes.Status201Created);
        }, cancellationToken, serializeOrganization: false);
    }

    private static async Task<IResult> CloseAsync(
        string organizationCode, string counterCode, TillCloseRequest? request, ClaimsPrincipal user, JanusDbContext db, IConfiguration configuration,
        TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (request is null || request.RequestId == Guid.Empty)
            return InvalidRequestId();
        if (!CashCount.TryRead(request.Pieces, out var counted, out var denominations))
            return Results.BadRequest(new { error = "invalid_count", message = "pieces must give a number for known coins and notes only." });
        if (request.CardMillimes is not { } card || card is < 0 or > AccountingRules.MaxMillimes)
            return Results.BadRequest(new { error = "invalid_card_total", message = "cardMillimes must be zero or more." });
        if (!ShortText.TryRead(request.Note, TillClosing.NoteMaxLength, out var note))
            return Results.BadRequest(new { error = "invalid_note", message = $"note has at most {TillClosing.NoteMaxLength} characters." });
        var (counter, error) = await FindCounterAsync(organizationCode, counterCode, user, db, cancellationToken);
        if (counter is null)
            return error!;
        return await ReferentialTransaction.RunAsync(db, configuration, organizationCode, async organization =>
        {
            await LockAsync(db, counter.Id, cancellationToken);
            var replay = await db.TillClosings.AsNoTracking().SingleOrDefaultAsync(c => c.CounterId == counter.Id && c.RequestId == request.RequestId, cancellationToken);
            if (replay is not null)
                return replay.Denominations == denominations && replay.CountedCardMillimes == card ? Results.Ok(ViewOf(replay)) : RequestConflict();
            if (await OpenTillAsync(db, counter.Id, cancellationToken) is not { } opening)
                return Results.Conflict(new { error = "till_not_open", message = "This till is not open." });

            var covered = await LastCoveredAsync(db, counter.Id, cancellationToken);
            var totals = await TotalsAsync(db, counter.Id, covered, opening.Id, cancellationToken);
            var closing = new TillClosing
            {
                OrganizationId = organization.Id, CounterId = counter.Id, CounterCode = counter.Code, OpeningId = opening.Id, RequestId = request.RequestId,
                ServiceDay = opening.ServiceDay, FirstSaleNumber = covered + 1, LastSaleNumber = totals.LastNumber, SaleCount = totals.Count, FloatMillimes = opening.FloatMillimes,
                ExpectedCashMillimes = opening.FloatMillimes + totals.Cash, ExpectedCardMillimes = totals.Card, CountedCashMillimes = counted, CountedCardMillimes = card,
                Denominations = denominations, Note = note, ClosedBy = ReferentialTransaction.ActorOf(user), ClosedAt = timeProvider.GetUtcNow()
            };
            db.TillClosings.Add(closing);
            await db.SaveChangesAsync(cancellationToken);
            return Results.Json(ViewOf(closing), statusCode: StatusCodes.Status201Created);
        }, cancellationToken, serializeOrganization: false);
    }

    /// <summary>Vue d'une caisse fermée, écarts compris.</summary>
    internal static TillClosingView ViewOf(TillClosing c) => new(
        c.Id, c.CounterCode, c.ServiceDay, c.ClosedAt, c.ClosedBy, c.SaleCount, c.FloatMillimes,
        c.ExpectedCashMillimes, c.CountedCashMillimes, c.CountedCashMillimes - c.ExpectedCashMillimes,
        c.ExpectedCardMillimes, c.CountedCardMillimes, c.CountedCardMillimes - c.ExpectedCardMillimes, c.Denominations, c.Note);

    internal sealed record Counter(int Id, string Code, string Label, bool Active);

    private sealed record Totals(long LastNumber, int Count, long Cash, long Card);

    /// <summary>Guichet de la société. Un agent n'agit que sur le guichet qui lui est confié ; un responsable agit sur tous.</summary>
    internal static async Task<(Counter? Counter, IResult? Error)> FindCounterAsync(
        string organizationCode, string counterCode, ClaimsPrincipal user, JanusDbContext db, CancellationToken cancellationToken)
    {
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return (null, error);
        var code = OrganizationCodes.Normalize(counterCode);
        var counter = await db.Terminals.AsNoTracking()
            .Where(t => t.OrganizationId == organization.Id && t.Code == code && t.EquipmentType == EquipmentTypes.Counter)
            .Select(t => new Counter(t.Id, t.Code, t.Label, t.Status == TerminalStatus.Active)).SingleOrDefaultAsync(cancellationToken);
        if (counter is null)
            return (null, Results.NotFound(new { error = "counter_not_found", message = "This organization has no such counter." }));
        if (user.IsInRole(AccountRoles.CounterClerk))
        {
            var accountId = JanusClaims.GetAccountId(user);
            if (!await db.Accounts.AsNoTracking().AnyAsync(a => a.Id == accountId && a.CounterId == counter.Id, cancellationToken))
                return (null, Results.Json(new { error = "counter_not_assigned", message = "This counter is not assigned to you." }, statusCode: StatusCodes.Status403Forbidden));
        }
        return (counter, null);
    }

    private static async Task<TillStateResponse> ReadStateAsync(JanusDbContext db, Counter counter, CancellationToken cancellationToken)
    {
        var opening = await OpenTillAsync(db, counter.Id, cancellationToken);
        var last = await db.TillClosings.AsNoTracking().Where(c => c.CounterId == counter.Id).OrderByDescending(c => c.Id).FirstOrDefaultAsync(cancellationToken);
        var covered = last?.LastSaleNumber ?? 0;
        var sales = opening is null ? 0
            : await db.Sales.CountAsync(s => s.CounterId == counter.Id && s.SaleNumber > covered, cancellationToken)
                + await db.CounterPassSales.CountAsync(s => s.OpeningId == opening.Id, cancellationToken);
        return new TillStateResponse(counter.Code, counter.Label, opening is not null, opening?.ServiceDay, opening?.OpenedAt, opening?.OpenedBy, opening?.FloatMillimes,
            sales, last is null ? null : ViewOf(last));
    }

    internal static Task<TillOpening?> OpenTillAsync(JanusDbContext db, int counterId, CancellationToken cancellationToken) =>
        db.TillOpenings.AsNoTracking().Where(o => o.CounterId == counterId && !db.TillClosings.Any(c => c.OpeningId == o.Id)).SingleOrDefaultAsync(cancellationToken);

    private static async Task<long> LastCoveredAsync(JanusDbContext db, int counterId, CancellationToken cancellationToken) =>
        await db.TillClosings.Where(c => c.CounterId == counterId).MaxAsync(c => (long?)c.LastSaleNumber, cancellationToken) ?? 0;

    /// <summary>
    /// Ventes signées reçues après le numéro <paramref name="covered"/> et titres vendus dans cette caisse : leur total par moyen, espèces
    /// par défaut.
    /// </summary>
    private static async Task<Totals> TotalsAsync(JanusDbContext db, int counterId, long covered, long openingId, CancellationToken cancellationToken)
    {
        var rows = await db.Sales.AsNoTracking().Where(s => s.CounterId == counterId && s.SaleNumber > covered)
            .Select(s => new { s.SaleNumber, s.AmountMillimes, ByCard = db.SalePayments.Any(p => p.CounterId == counterId && p.SaleNumber == s.SaleNumber && p.Method == PaymentMethods.BankCard) })
            .GroupBy(s => s.ByCard)
            .Select(g => new { ByCard = g.Key, Last = g.Max(s => s.SaleNumber), Count = g.Count(), Amount = g.Sum(s => (long)s.AmountMillimes) })
            .ToListAsync(cancellationToken);
        var passes = await db.CounterPassSales.AsNoTracking().Where(s => s.OpeningId == openingId)
            .GroupBy(s => s.Method == PaymentMethods.BankCard).Select(g => new { ByCard = g.Key, Count = g.Count(), Amount = g.Sum(s => (long)s.AmountMillimes) }).ToListAsync(cancellationToken);
        long Of(bool byCard) => rows.Where(r => r.ByCard == byCard).Sum(r => r.Amount) + passes.Where(p => p.ByCard == byCard).Sum(p => p.Amount);
        return new Totals(rows.Count == 0 ? covered : rows.Max(r => r.Last), rows.Sum(r => r.Count) + passes.Sum(p => p.Count), Of(false), Of(true));
    }

    internal static Task<int> LockAsync(JanusDbContext db, int counterId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({TillLockKey}, {counterId})", cancellationToken);

    /// <summary>Un guichet retiré du service ne vend plus ; sa caisse ouverte peut encore être comptée.</summary>
    internal static IResult Revoked() =>
        Results.Conflict(new { error = "counter_revoked", message = "This counter is no longer in service." });

    private static IResult InvalidRequestId() =>
        Results.BadRequest(new { error = "invalid_request_id", message = "A client-generated requestId (UUID) is required." });

    private static IResult RequestConflict() =>
        Results.Conflict(new { error = "request_id_conflict", message = "This requestId was already used with different content." });
}
