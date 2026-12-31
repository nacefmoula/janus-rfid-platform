using System.Globalization;
using System.Security.Claims;
using System.Text;
using Janus.Api.Features.Network;
using Janus.Api.Features.Passages;
using Janus.Api.Features.Sales;
using Janus.Api.Infrastructure.Persistence;
using Janus.Api.Security;
using Janus.Domain.Accounting;
using Janus.Domain.Accounts;
using Janus.Domain.Catalog;
using Janus.Domain.Sales;
using Janus.Domain.Subscriptions;
using Janus.Domain.Terminals;
using Janus.Domain.Tills;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Accounting;

/// <summary>
/// Mois comptables : résumé, étalement, répartition, compensation, écritures et fermeture. Tout se calcule des ventes signées ; un mois
/// fermé garde ses écritures, chaînées avec celles du mois précédent.
/// </summary>
public static class MonthEndpoints
{
    /// <summary>Durée maximale d'un étalement demandé, en mois.</summary>
    public const int MaxSpreadMonths = 13;

    /// <summary>Enregistre les routes.</summary>
    public static IEndpointRouteBuilder MapAccountingMonthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var read = endpoints.MapGroup("/api/organizations/{organizationCode}/accounting/months")
            .RequireAuthorization(AccountPermissions.AccountingRead).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        read.MapGet("", ListAsync);
        read.MapGet("/{month}", SummaryAsync);
        read.MapGet("/{month}/compensation", CompensationAsync);
        read.MapGet("/{month}/spread", SpreadAsync);
        read.MapGet("/{month}/line-shares", LineSharesAsync);
        read.MapGet("/{month}/entries", EntriesAsync);
        read.MapGet("/{month}/entries.csv", EntriesCsvAsync);
        endpoints.MapPost("/api/organizations/{organizationCode}/accounting/months/{month}/closing", CloseAsync)
            .RequireAuthorization(AccountPermissions.AccountingManage).RequireRateLimiting(JanusRateLimitPolicies.Admin);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(string organizationCode, JanusDbContext db, TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken)
    {
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        if (organization is null)
            return error!;
        var current = AccountingStore.MonthOf(clock.ServiceDayOf(timeProvider.GetUtcNow()));
        var month = await AccountingStore.FirstMonthAsync(db, organization.Id, cancellationToken) ?? current;
        var closed = await db.AccountingMonths.AsNoTracking().Where(m => m.OrganizationId == organization.Id).ToDictionaryAsync(m => m.Month, cancellationToken);
        var items = new List<MonthItem>();
        for (; month <= current; month = month.AddMonths(1))
            items.Add(AccountingStore.ItemOf(month, closed.GetValueOrDefault(month)));
        items.Reverse();
        return Results.Ok(new { items });
    }

    private static Task<IResult> SummaryAsync(string organizationCode, string month, JanusDbContext db, TimeProvider timeProvider, ServiceDayClock clock, CancellationToken cancellationToken) =>
        WithMonthAsync(organizationCode, month, db, async window =>
        {
            var sales = AccountingStore.SalesOf(db, window);
            var groups = await AccountingStore.MonthGroupsAsync(db, window, cancellationToken);
            var running = await AccountingStore.RunningGroupsAsync(db, window, cancellationToken);
            var tills = await AccountingStore.TillsAsync(db, window.OrganizationId, window.Month, window.End, cancellationToken);
            var passes = await AccountingStore.CounterPasses(db, window.OrganizationId, window.Month, window.End)
                .GroupBy(p => new { p.CounterId, p.CounterCode, p.ByCard, p.Counted })
                .Select(g => new { g.Key.CounterId, g.Key.CounterCode, g.Key.ByCard, g.Key.Counted, Count = g.LongCount(), Amount = g.Sum(p => p.AmountMillimes) }).ToListAsync(cancellationToken);
            var signed = await sales.GroupBy(s => new { s.CounterId, s.CounterCode })
                .Select(g => new { g.Key.CounterId, g.Key.CounterCode, Amount = g.Sum(s => (long)s.AmountMillimes) }).ToListAsync(cancellationToken);
            var sold = signed.Concat(passes.Select(p => new { p.CounterId, p.CounterCode, p.Amount })).GroupBy(c => new { c.CounterId, c.CounterCode }).ToList();
            var sellers = sold.Select(g => g.Key.CounterId).ToList();
            var labels = await db.Terminals.AsNoTracking().Where(t => sellers.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Label, cancellationToken);
            var counters = sold.Select(g => new MonthCounter(g.Key.CounterCode, labels[g.Key.CounterId], g.Sum(c => c.Amount))).ToList();
            var saleCount = await sales.LongCountAsync(cancellationToken) + passes.Sum(p => p.Count);
            var late = await sales.LongCountAsync(s => s.ServiceDay < window.Month, cancellationToken);
            var notCounted = AccountingStore.NotCovered(db, sales).Select(s => new { s.AmountMillimes, ByCard = db.SalePayments.Any(p => p.CounterId == s.CounterId && p.SaleNumber == s.SaleNumber && p.Method == PaymentMethods.BankCard) });
            long PassesNotCounted(bool byCard) => passes.Where(p => !p.Counted && p.ByCard == byCard).Sum(p => p.Amount);
            var cashNotCounted = await notCounted.Where(s => !s.ByCard).SumAsync(s => (long)s.AmountMillimes, cancellationToken) + PassesNotCounted(false);
            var cardNotCounted = await notCounted.Where(s => s.ByCard).SumAsync(s => (long)s.AmountMillimes, cancellationToken) + PassesNotCounted(true);
            var cardDays = await db.BankMatches.AsNoTracking()
                .Where(m => m.OrganizationId == window.OrganizationId && m.CancelledAt == null && m.CardDay >= window.Month && m.CardDay <= window.End)
                .Select(m => m.CardDay!.Value).ToListAsync(cancellationToken);
            var banked = await db.BankDeposits.AsNoTracking()
                .Where(d => d.OrganizationId == window.OrganizationId && db.BankMatches.Any(m => m.DepositId == d.Id && m.CancelledAt == null))
                .Select(d => d.Reference).ToListAsync(cancellationToken);

            // Vente en ligne : ni caisse ni comptage. Son argent attend les virements du prestataire, qui ne se rapprochent pas encore.
            var online = groups.Where(g => g.CounterCode == AccountingStore.OnlineCounter).ToList();
            var onlineAmount = online.Sum(g => g.Amount * g.Count);
            if (online.Count > 0)
                counters.Add(new MonthCounter(AccountingStore.OnlineCounter, "Vente en ligne", onlineAmount));
            saleCount += online.Sum(g => g.Count);
            cardNotCounted += onlineAmount;

            var collected = groups.Sum(g => g.Amount * g.Count);
            var card = groups.Where(g => g.ByCard).Sum(g => g.Amount * g.Count);
            var net = groups.Sum(g => g.Net);
            var fees = groups.Where(g => !g.IsSpread).Sum(g => g.Net);
            var earned = AccountingStore.SubscriptionsEarned(window, groups, running) + fees;
            var deferred = groups.Concat(running).Sum(g => g.Net - g.EarnedThrough(window.End));
            var money = new MonthMoney(
                cashNotCounted,
                tills.Where(t => t.DepositReference is null).Sum(t => t.ToDepositMillimes),
                tills.Where(t => t.DepositReference is not null && !banked.Contains(t.DepositReference, StringComparer.Ordinal)).Sum(t => t.ToDepositMillimes),
                tills.Where(t => t.DepositReference is not null && banked.Contains(t.DepositReference, StringComparer.Ordinal)).Sum(t => t.ToDepositMillimes),
                cardNotCounted + tills.Where(t => !cardDays.Contains(t.Closing.ServiceDay)).Sum(t => t.Closing.CountedCardMillimes),
                tills.Where(t => cardDays.Contains(t.Closing.ServiceDay)).Sum(t => t.Closing.CountedCardMillimes));
            return Results.Ok(new MonthSummary(
                AccountingStore.ItemOf(window.Month, window.Closed), saleCount, late, collected, collected - card, card, collected - net, window.Settings.VatPermille,
                earned, deferred, tills.Where(t => t.Review is not null).Sum(t => t.DifferenceMillimes),
                [.. counters.OrderByDescending(c => c.AmountMillimes).ThenBy(c => c.CounterCode, StringComparer.Ordinal)],
                EarnedIn(window, groups), Flows(window, groups, await ProductNamesAsync(db, window, cancellationToken)), money, await AccountingStore.BlockersAsync(db, window, clock.ServiceDayOf(timeProvider.GetUtcNow()), cancellationToken)));
        }, cancellationToken);

    /// <summary>Mois où les ventes du mois sont gagnées.</summary>
    private static List<MonthShare> EarnedIn(MonthWindow window, List<SaleGroup> groups)
    {
        var last = groups.Where(g => g.IsSpread).Select(g => AccountingStore.MonthOf(g.Last!.Value)).Append(window.Month).Max();
        var shares = new List<MonthShare>();
        var before = 0L;
        for (var month = window.Month; month <= last; month = month.AddMonths(1))
        {
            var through = groups.Sum(g => g.EarnedThrough(AccountingRules.EndOf(month)));
            if (through != before)
                shares.Add(new MonthShare(AccountingStore.CodeOf(month), through - before));
            before = through;
        }
        return shares;
    }

    /// <summary>Noms des produits de la société.</summary>
    private static Task<Dictionary<string, string>> ProductNamesAsync(JanusDbContext db, MonthWindow window, CancellationToken cancellationToken) =>
        db.Products.AsNoTracking().Where(p => p.OrganizationId == window.OrganizationId).ToDictionaryAsync(p => p.Code, p => p.Name, cancellationToken);

    /// <summary>Chemins de l'argent, du plus gros au plus petit.</summary>
    private static List<MonthFlow> Flows(MonthWindow window, List<SaleGroup> groups, Dictionary<string, string> products)
    {
        var next = AccountingRules.EndOf(window.Month.AddMonths(1));
        return [.. groups.GroupBy(g => (g.CounterCode, g.Type, g.ProductCode)).Select(flow =>
        {
            var card = flow.Where(g => g.ByCard).Sum(g => g.Amount * g.Count);
            var paid = flow.Sum(g => g.Amount * g.Count);
            var net = flow.Sum(g => g.Net);
            var now = flow.Sum(g => g.EarnedThrough(window.End));
            var soon = flow.Sum(g => g.EarnedThrough(next));
            return new MonthFlow(
                flow.Key.CounterCode, flow.Key.Type, flow.Key.ProductCode, flow.Key.ProductCode is { } code ? products.GetValueOrDefault(code) : null,
                paid - card, card, paid - net, now, soon - now, net - soon);
        }).OrderByDescending(f => f.CashMillimes + f.CardMillimes).ThenBy(f => f.CounterCode, StringComparer.Ordinal).ThenBy(f => f.ProductCode, StringComparer.Ordinal)];
    }

    private static Task<IResult> CompensationAsync(string organizationCode, string month, JanusDbContext db, CancellationToken cancellationToken) =>
        WithMonthAsync(organizationCode, month, db, async window =>
        {
            // Prix plein : celui du profil civil, pour le même produit et la même grille que la vente.
            var rows = await AccountingStore.SalesOf(db, window)
                .Where(s => s.Type == SaleTypes.Subscription && s.ProfileCode != null)
                .Select(s => new
                {
                    s.ProfileCode, s.AmountMillimes,
                    // Le justificatif est présenté quand le profil est écrit : à l'émission de la carte ou au renouvellement des droits.
                    HasProof = db.Sales.Where(a => s.CardId != null && a.CardId == s.CardId && a.SoldAt <= s.SoldAt
                                                   && (a.Type == SaleTypes.CardIssue || a.Type == SaleTypes.ProfileRenewal))
                        .OrderByDescending(a => a.SoldAt).ThenByDescending(a => a.Id).Select(a => a.ProofId != null && a.ProfileCode == s.ProfileCode).FirstOrDefault(),
                    Full = (from g in db.PriceGrids
                            where g.OrganizationId == s.OrganizationId && g.Version == s.GridVersion
                            join e in db.PriceGridEntries on g.Id equals e.PriceGridId
                            join p in db.Products on e.ProductId equals p.Id
                            join f in db.Profiles on e.ProfileId equals f.Id
                            where p.Code == s.ProductCode && f.Nature == ProfileNatures.Civil
                            select (int?)e.PriceMillimes).Max()
                })
                // Vente en ligne : le justificatif est celui que l'agent a vu en accordant le dossier.
                .Concat(db.DigitalPasses.AsNoTracking().Where(p => p.OrganizationId == window.OrganizationId && p.SoldOn >= window.Month && p.SoldOn <= window.End)
                    .Select(p => new
                    {
                        ProfileCode = (string?)p.ProfileCode, p.AmountMillimes,
                        HasProof = db.SubscriptionApplications.Any(a => a.Id == p.ApplicationId && a.ProofId != null),
                        Full = (from g in db.PriceGrids
                                where g.OrganizationId == p.OrganizationId && g.Version == p.GridVersion
                                join e in db.PriceGridEntries on g.Id equals e.PriceGridId
                                join q in db.Products on e.ProductId equals q.Id
                                join f in db.Profiles on e.ProfileId equals f.Id
                                where q.Code == p.ProductCode && f.Nature == ProfileNatures.Civil
                                select (int?)e.PriceMillimes).Max()
                    }))
                .GroupBy(s => s).Select(g => new { g.Key, Count = g.LongCount() }).ToListAsync(cancellationToken);
            var profiles = await db.Profiles.AsNoTracking().Where(p => p.OrganizationId == window.OrganizationId && p.Nature != ProfileNatures.Civil)
                .Select(p => new { p.Code, Name = db.ProfileVersions.Where(v => v.ProfileId == p.Id).OrderByDescending(v => v.Version).Select(v => v.Name).First() })
                .OrderBy(p => p.Code).ToListAsync(cancellationToken);
            var lines = profiles.Select(profile =>
            {
                var own = rows.Where(r => r.Key.ProfileCode == profile.Code).ToList();
                var kept = own.Where(r => r.Key.HasProof && r.Key.Full is not null).ToList();
                var full = kept.Sum(r => r.Key.Full!.Value * r.Count);
                var paid = kept.Sum(r => r.Key.AmountMillimes * r.Count);
                return new CompensationLine(profile.Code, profile.Name, own.Sum(r => r.Count), own.Where(r => !r.Key.HasProof).Sum(r => r.Count),
                    own.Where(r => r.Key.HasProof && r.Key.Full is null).Sum(r => r.Count), full, paid, kept.Sum(r => Math.Max(0L, r.Key.Full!.Value - r.Key.AmountMillimes) * r.Count));
            }).ToList();
            return Results.Ok(new CompensationView(window.Code, window.Closed is not null, lines, lines.Sum(l => l.DueMillimes)));
        }, cancellationToken);

    private static Task<IResult> SpreadAsync(string organizationCode, string month, int? months, JanusDbContext db, CancellationToken cancellationToken)
    {
        var length = months ?? 3;
        if (length is < 1 or > MaxSpreadMonths)
            return Task.FromResult(Results.BadRequest(new { error = "invalid_months", message = $"months must be between 1 and {MaxSpreadMonths}." }));
        return WithMonthAsync(organizationCode, month, db, async window =>
        {
            var groups = await AccountingStore.MonthGroupsAsync(db, window, cancellationToken);
            var days = AccountingRules.EndOf(window.Month.AddMonths(length - 1)).DayNumber - window.Month.DayNumber + 1;
            var sold = new long[days];
            var earned = new long[days];
            for (var i = 0; i < days; i++)
            {
                var day = window.Month.AddDays(i);
                foreach (var g in groups.Where(g => g.Day <= day))
                {
                    sold[i] += g.Net;
                    earned[i] += g.EarnedThrough(day);
                }
            }
            var products = await ProductNamesAsync(db, window, cancellationToken);
            var weeks = groups.Where(g => g.IsSpread && g.ProductCode is not null).GroupBy(g => (Week: WeekOf(g.Day < window.Month ? window.Month : g.Day), Product: g.ProductCode!))
                .OrderBy(g => g.Key.Week).ThenBy(g => g.Key.Product, StringComparer.Ordinal)
                .Select(g => new SpreadWeek(g.Key.Week, g.Key.Product, products.GetValueOrDefault(g.Key.Product, g.Key.Product), g.Min(x => x.First!.Value), g.Max(x => x.Last!.Value), g.Sum(x => x.Net))).ToList();
            return Results.Ok(new SpreadView(window.Month, sold, earned, weeks));
        }, cancellationToken);
    }

    /// <summary>Lundi de la semaine d'une journée.</summary>
    private static DateOnly WeekOf(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    private static Task<IResult> LineSharesAsync(string organizationCode, string month, JanusDbContext db, ServiceDayClock clock, CancellationToken cancellationToken) =>
        WithMonthAsync(organizationCode, month, db, async window =>
        {
            var groups = await AccountingStore.MonthGroupsAsync(db, window, cancellationToken);
            var running = await AccountingStore.RunningGroupsAsync(db, window, cancellationToken);
            long Earned(bool digital) => AccountingStore.SubscriptionsEarned(window, groups.Where(g => g.Digital == digital), running.Where(g => g.Digital == digital))
                + groups.Where(g => g.Digital == digital && !g.IsSpread).Sum(g => g.Net);
            var (cards, passes) = (Earned(false), Earned(true));
            var passages = await db.EdgePassages.AsNoTracking()
                .Accepted().Where(p => p.OrganizationId == window.OrganizationId && p.ServiceDay >= window.Month && p.ServiceDay <= window.End)
                .GroupBy(p => p.LineId).Select(g => new { Line = g.Key, Count = g.LongCount() }).ToListAsync(cancellationToken);
            var boardings = await PassageQueries.BoardingsByLineAsync(db, window.OrganizationId, window.Month, window.End, clock, cancellationToken);
            var lines = passages.Where(p => p.Line is not null).Select(p => p.Line!).Union(boardings.Keys.Where(l => l != JourneySources.UnknownLine), StringComparer.Ordinal)
                .Select(l => (Line: l, Passages: passages.Where(p => p.Line == l).Sum(p => p.Count), Boardings: boardings.GetValueOrDefault(l)))
                .OrderByDescending(l => l.Passages + l.Boardings).ThenBy(l => l.Line, StringComparer.Ordinal).ToList();
            var shares = LineAllocation.Split(cards, passes, [.. lines.Select(l => l.Passages)], [.. lines.Select(l => l.Boardings)]);
            return Results.Ok(new LineSharesView(window.Code, cards + passes, passes, [.. lines.Select((l, i) => new LineShare(l.Line, l.Passages, l.Boardings, shares[i]))],
                passages.Where(p => p.Line is null).Sum(p => p.Count) + boardings.GetValueOrDefault(JourneySources.UnknownLine)));
        }, cancellationToken);

    private static Task<IResult> EntriesAsync(string organizationCode, string month, JanusDbContext db, CancellationToken cancellationToken) =>
        WithMonthAsync(organizationCode, month, db, async window =>
        {
            var entries = await ReadEntriesAsync(db, window, cancellationToken);
            return Results.Ok(new EntriesView(AccountingStore.ItemOf(window.Month, window.Closed), entries, entries.Sum(e => e.DebitMillimes), entries.Sum(e => e.CreditMillimes)));
        }, cancellationToken);

    private static Task<IResult> EntriesCsvAsync(string organizationCode, string month, JanusDbContext db, CancellationToken cancellationToken) =>
        WithMonthAsync(organizationCode, month, db, async window =>
        {
            var text = new StringBuilder("Date;Journal;Compte;Libellé;Débit;Crédit\r\n");
            foreach (var e in await ReadEntriesAsync(db, window, cancellationToken))
                text.Append(CultureInfo.InvariantCulture, $"{e.Day:dd/MM/yyyy};{e.Journal};{e.Account};{CsvText(e.Label)};{Dinars(e.DebitMillimes)};{Dinars(e.CreditMillimes)}\r\n");
            // Marque d'ordre des octets : les tableurs reconnaissent l'UTF-8.
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(text.ToString())).ToArray();
            var state = window.Closed is null ? "provisoires" : "definitives";
            return Results.File(bytes, "text/csv; charset=utf-8", $"ecritures-{window.Code}-{state}.csv");
        }, cancellationToken);

    private static async Task<List<EntryView>> ReadEntriesAsync(JanusDbContext db, MonthWindow window, CancellationToken cancellationToken) =>
        window.Closed is { } closed
            ? await db.AccountingEntries.AsNoTracking().Where(e => e.MonthId == closed.Id).OrderBy(e => e.Number)
                .Select(e => new EntryView(e.Day, e.Journal, e.Account, e.Label, e.DebitMillimes, e.CreditMillimes)).ToListAsync(cancellationToken)
            : [.. (await AccountingStore.BuildEntriesAsync(db, window, cancellationToken)).Select(l => new EntryView(l.Day, l.Journal, l.Account, l.Label, l.DebitMillimes, l.CreditMillimes))];

    /// <summary>Montant en dinars, virgule décimale, trois décimales ; vide pour zéro.</summary>
    internal static string Dinars(long millimes) => millimes == 0 ? "" : string.Create(CultureInfo.InvariantCulture, $"{millimes / 1000},{millimes % 1000:000}");

    /// <summary>Texte d'une cellule : toujours entre guillemets, et jamais lu comme une formule par un tableur.</summary>
    internal static string CsvText(string text)
    {
        var safe = text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + text : text;
        return $"\"{safe.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }

    private static async Task<IResult> CloseAsync(
        string organizationCode, string month, ClaimsPrincipal user, JanusDbContext db, IConfiguration configuration, TimeProvider timeProvider, ServiceDayClock clock,
        CancellationToken cancellationToken)
    {
        if (!AccountingRules.TryParseMonth(month, out var first))
            return InvalidMonth();
        return await ReferentialTransaction.RunAsync(db, configuration, organizationCode, async organization =>
        {
            // Les journaux des guichets sont tenus le temps de la fermeture : aucune vente ne prend un rang pendant le calcul.
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock({SaleBatchEndpoints.CounterJournalLockClass}, c.\"Id\") FROM (SELECT \"Id\" FROM \"Terminals\" WHERE \"OrganizationId\" = {organization.Id} AND \"EquipmentType\" = {EquipmentTypes.Counter} ORDER BY \"Id\") c",
                cancellationToken);
            var window = await AccountingStore.WindowAsync(db, organization.Id, first, cancellationToken);
            if (window.Closed is not null)
                return Results.Conflict(new { error = "month_already_closed", message = "This month is already closed." });
            if (await AccountingStore.FirstMonthAsync(db, organization.Id, cancellationToken) is not { } start || first < start)
                return Results.Conflict(new { error = "month_without_sales", message = "This organization had no sales yet in this month." });
            var blockers = await AccountingStore.BlockersAsync(db, window, clock.ServiceDayOf(timeProvider.GetUtcNow()), cancellationToken);
            if (blockers.Count > 0)
                return Results.Conflict(new { error = "month_not_ready", message = "This month cannot be closed yet.", blockers });

            // Une société qui ne vend que des titres numériques n'a aucune vente signée.
            var lastSaleId = await db.Sales.Where(s => s.OrganizationId == organization.Id).MaxAsync(s => (long?)s.Id, cancellationToken) ?? 0;
            var closing = await AccountingStore.CloseAsync(db, window, lastSaleId, ReferentialTransaction.ActorOf(user), timeProvider.GetUtcNow(), cancellationToken);
            return Results.Json(AccountingStore.ItemOf(first, closing), statusCode: StatusCodes.Status201Created);
        }, cancellationToken);
    }

    internal static IResult InvalidMonth() => Results.BadRequest(new { error = "invalid_month", message = "month must be yyyy-MM." });

    /// <summary>Lit la société et le mois, puis exécute la lecture.</summary>
    internal static async Task<IResult> WithMonthAsync(string organizationCode, string month, JanusDbContext db, Func<MonthWindow, Task<IResult>> read, CancellationToken cancellationToken)
    {
        if (!AccountingRules.TryParseMonth(month, out var first))
            return InvalidMonth();
        var (organization, error) = await ReferentialTransaction.FindOrganizationAsync(db, organizationCode, cancellationToken);
        return organization is null ? error! : await read(await AccountingStore.WindowAsync(db, organization.Id, first, cancellationToken));
    }
}
