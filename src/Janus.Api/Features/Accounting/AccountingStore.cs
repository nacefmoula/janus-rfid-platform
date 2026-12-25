using System.Globalization;
using Janus.Api.Features.Tills;
using Janus.Api.Infrastructure.Persistence;
using Janus.Domain.Accounting;
using Janus.Domain.Organizations;
using Janus.Domain.Passes;
using Janus.Domain.Sales;
using Janus.Domain.Tills;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Accounting;

/// <summary>
/// Fenêtre d'un mois comptable : ce qui lui appartient. Une vente reçue après la fermeture de son mois va dans le premier mois ouvert,
/// donc un mois fermé ne change jamais et aucune vente n'est oubliée.
/// </summary>
/// <param name="OrganizationId">Société.</param>
/// <param name="Month">Premier jour du mois.</param>
/// <param name="Closed">Fermeture, si le mois est fermé.</param>
/// <param name="Previous">Fermeture du mois précédent, s'il est fermé.</param>
/// <param name="Settings">Réglages appliqués.</param>
internal sealed record MonthWindow(int OrganizationId, DateOnly Month, AccountingMonth? Closed, AccountingMonth? Previous, AccountingSettings Settings)
{
    /// <summary>Dernier jour du mois.</summary>
    public DateOnly End => AccountingRules.EndOf(Month);
    /// <summary>Mois <c>yyyy-MM</c>.</summary>
    public string Code => AccountingStore.CodeOf(Month);
}

/// <summary>Ventes identiques, regroupées.</summary>
internal sealed record SaleGroup(
    string CounterCode, string? ProductCode, DateOnly Day, string Type, long Amount, DateOnly? First, DateOnly? Last, bool ByCard, int VatPermille, long Count, bool Digital = false)
{
    /// <summary>Montant hors taxe d'une vente.</summary>
    public long UnitNet => RevenueSpread.WithoutVat(Amount, VatPermille);
    /// <summary>Montant hors taxe du groupe.</summary>
    public long Net => UnitNet * Count;
    /// <summary>Indique un abonnement, gagné jour après jour ; les frais de carte sont gagnés tout de suite.</summary>
    public bool IsSpread => First is not null && Last is not null && Amount > 0;

    /// <summary>Part gagnée jusqu'à un jour compris. Un abonnement qui a commencé avant sa vente rattrape le début d'un coup.</summary>
    public long EarnedThrough(DateOnly day) =>
        Count * (IsSpread ? RevenueSpread.EarnedThrough(UnitNet, First!.Value, Last!.Value, day) : UnitNet);
}

/// <summary>Titre numérique vendu à un guichet.</summary>
internal sealed class CounterPassLine
{
    /// <summary>Guichet.</summary>
    public int CounterId { get; init; }
    /// <summary>Code du guichet.</summary>
    public required string CounterCode { get; init; }
    /// <summary>Journée de service.</summary>
    public DateOnly ServiceDay { get; init; }
    /// <summary>Montant encaissé.</summary>
    public long AmountMillimes { get; init; }
    /// <summary>Payé par carte.</summary>
    public bool ByCard { get; init; }
    /// <summary>La caisse qui le contient est fermée.</summary>
    public bool Counted { get; init; }
}

/// <summary>Lectures communes aux écrans et aux écritures de la comptabilité.</summary>
internal static class AccountingStore
{
    /// <summary>Mois <c>yyyy-MM</c>.</summary>
    public static string CodeOf(DateOnly month) => month.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    /// <summary>Premier jour du mois d'une journée.</summary>
    public static DateOnly MonthOf(DateOnly day) => new(day.Year, day.Month, 1);

    /// <summary>Réglages en vigueur : la dernière version, ou les valeurs proposées.</summary>
    public static async Task<AccountingSettings> SettingsAsync(JanusDbContext db, int organizationId, CancellationToken cancellationToken) =>
        await db.AccountingSettings.AsNoTracking().Where(s => s.OrganizationId == organizationId).OrderByDescending(s => s.Version).FirstOrDefaultAsync(cancellationToken)
        ?? AccountingRules.Defaults(organizationId);

    /// <summary>Nom de la vente en ligne dans les totaux par guichet (ADR-018).</summary>
    public const string OnlineCounter = "EN-LIGNE";

    /// <summary>Premier mois qui a une vente, ou null si la société n'a rien vendu.</summary>
    public static async Task<DateOnly?> FirstMonthAsync(JanusDbContext db, int organizationId, CancellationToken cancellationToken)
    {
        var counter = await db.Sales.Where(s => s.OrganizationId == organizationId).MinAsync(s => (DateOnly?)s.ServiceDay, cancellationToken);
        var online = await db.DigitalPasses.Where(p => p.OrganizationId == organizationId && p.AmountMillimes > 0).MinAsync(p => (DateOnly?)p.SoldOn, cancellationToken);
        return (counter, online) switch
        {
            (null, null) => null,
            ({ } a, { } b) => MonthOf(a < b ? a : b),
            _ => MonthOf((counter ?? online)!.Value)
        };
    }

    /// <summary>Fenêtre d'un mois.</summary>
    public static async Task<MonthWindow> WindowAsync(JanusDbContext db, int organizationId, DateOnly month, CancellationToken cancellationToken)
    {
        var previousMonth = month.AddMonths(-1);
        var closings = await db.AccountingMonths.AsNoTracking()
            .Where(m => m.OrganizationId == organizationId && (m.Month == month || m.Month == previousMonth)).ToListAsync(cancellationToken);
        var closed = closings.SingleOrDefault(m => m.Month == month);
        var settings = closed is { SettingsVersion: > 0 }
            ? await db.AccountingSettings.AsNoTracking().SingleAsync(s => s.OrganizationId == organizationId && s.Version == closed.SettingsVersion, cancellationToken)
            : closed is not null ? AccountingRules.Defaults(organizationId) : await SettingsAsync(db, organizationId, cancellationToken);
        return new MonthWindow(organizationId, month, closed, closings.SingleOrDefault(m => m.Month == previousMonth), settings);
    }

    /// <summary>Ventes qui appartiennent au mois.</summary>
    public static IQueryable<Sale> SalesOf(JanusDbContext db, MonthWindow window)
    {
        var sales = db.Sales.AsNoTracking().Where(s => s.OrganizationId == window.OrganizationId && s.ServiceDay <= window.End);
        if (window.Closed is { } closed)
            sales = sales.Where(s => s.Id <= closed.LastSaleId);
        return window.Previous is { } previous
            ? sales.Where(s => s.ServiceDay >= window.Month || s.Id > previous.LastSaleId)
            : sales.Where(s => s.ServiceDay >= window.Month);
    }

    /// <summary>Ventes des mois précédents, celles du mois exclues.</summary>
    private static IQueryable<Sale> SalesBefore(JanusDbContext db, MonthWindow window)
    {
        var sales = db.Sales.AsNoTracking().Where(s => s.OrganizationId == window.OrganizationId && s.ServiceDay < window.Month);
        return window.Previous is { } previous ? sales.Where(s => s.Id <= previous.LastSaleId) : sales;
    }

    /// <summary>
    /// Regroupe des ventes payantes identiques. Le taux de TVA d'une vente est celui du mois fermé qui la contient, ou
    /// <paramref name="openVat"/> si son mois est ouvert.
    /// </summary>
    public static async Task<List<SaleGroup>> GroupsAsync(JanusDbContext db, IQueryable<Sale> sales, int openVat, CancellationToken cancellationToken)
    {
        var rows = await sales.Where(s => s.AmountMillimes > 0)
            .Select(s => new
            {
                s.CounterCode, s.ProductCode, s.ServiceDay, s.Type, s.AmountMillimes, s.FirstServiceDay, s.LastServiceDay,
                ByCard = db.SalePayments.Any(p => p.CounterId == s.CounterId && p.SaleNumber == s.SaleNumber && p.Method == PaymentMethods.BankCard),
                Vat = db.AccountingMonths.Where(m => m.OrganizationId == s.OrganizationId && m.LastSaleId >= s.Id && s.ServiceDay < m.Month.AddMonths(1))
                    .OrderBy(m => m.Month).Select(m => (int?)m.VatPermille).FirstOrDefault() ?? openVat
            })
            .GroupBy(s => s)
            .Select(g => new { g.Key, Count = g.LongCount() })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(r => new SaleGroup(
            r.Key.CounterCode, r.Key.ProductCode, r.Key.ServiceDay, r.Key.Type, r.Key.AmountMillimes, r.Key.FirstServiceDay, r.Key.LastServiceDay, r.Key.ByCard, r.Key.Vat, r.Count))];
    }

    /// <summary>
    /// Titres numériques, regroupés comme les ventes signées : au nom de leur guichet et avec leur moyen de paiement (ADR-020), ou en
    /// ligne et payés par carte. Leur date est celle du serveur : aucun n'arrive en retard, donc aucun ne change un mois fermé.
    /// </summary>
    private static async Task<List<SaleGroup>> PassGroupsAsync(JanusDbContext db, IQueryable<DigitalPass> passes, int openVat, CancellationToken cancellationToken)
    {
        var rows = await passes.Where(p => p.AmountMillimes > 0)
            .Select(p => new
            {
                p.ProductCode, p.SoldOn, p.AmountMillimes, p.FirstServiceDay, p.LastServiceDay,
                Counter = db.CounterPassSales.Where(s => s.PassId == p.Id).Select(s => s.CounterCode).FirstOrDefault() ?? OnlineCounter,
                InCash = db.CounterPassSales.Any(s => s.PassId == p.Id && s.Method == PaymentMethods.Cash),
                Vat = db.AccountingMonths.Where(m => m.OrganizationId == p.OrganizationId && p.SoldOn >= m.Month && p.SoldOn < m.Month.AddMonths(1)).Select(m => (int?)m.VatPermille).FirstOrDefault() ?? openVat
            })
            .GroupBy(p => p).Select(g => new { g.Key, Count = g.LongCount() }).ToListAsync(cancellationToken);
        return [.. rows.Select(r => new SaleGroup(
            r.Key.Counter, r.Key.ProductCode, r.Key.SoldOn, SaleTypes.Subscription, r.Key.AmountMillimes, r.Key.FirstServiceDay, r.Key.LastServiceDay, !r.Key.InCash, r.Key.Vat, r.Count, Digital: true))];
    }

    /// <summary>Titres numériques vendus aux guichets entre deux journées de service comprises, avec leur journée.</summary>
    public static IQueryable<CounterPassLine> CounterPasses(JanusDbContext db, int organizationId, DateOnly from, DateOnly to) =>
        from s in db.CounterPassSales.AsNoTracking()
        join p in db.DigitalPasses.AsNoTracking() on s.PassId equals p.Id
        where s.OrganizationId == organizationId && p.SoldOn >= @from && p.SoldOn <= to
        select new CounterPassLine
        {
            CounterId = s.CounterId, CounterCode = s.CounterCode, ServiceDay = p.SoldOn, AmountMillimes = s.AmountMillimes, ByCard = s.Method == PaymentMethods.BankCard,
            Counted = db.TillClosings.Any(c => c.OpeningId == s.OpeningId)
        };

    /// <summary>Ventes du mois regroupées, au guichet et en ligne.</summary>
    public static async Task<List<SaleGroup>> MonthGroupsAsync(JanusDbContext db, MonthWindow window, CancellationToken cancellationToken) =>
    [
        .. await GroupsAsync(db, SalesOf(db, window), window.Settings.VatPermille, cancellationToken),
        .. await PassGroupsAsync(db, db.DigitalPasses.AsNoTracking().Where(p => p.OrganizationId == window.OrganizationId && p.SoldOn >= window.Month && p.SoldOn <= window.End),
            window.Settings.VatPermille, cancellationToken)
    ];

    /// <summary>Abonnements des mois précédents qui servent encore dans le mois ou après.</summary>
    public static async Task<List<SaleGroup>> RunningGroupsAsync(JanusDbContext db, MonthWindow window, CancellationToken cancellationToken) =>
    [
        .. await GroupsAsync(db, SalesBefore(db, window).Where(s => s.LastServiceDay >= window.Month), window.Settings.VatPermille, cancellationToken),
        .. await PassGroupsAsync(db, db.DigitalPasses.AsNoTracking().Where(p => p.OrganizationId == window.OrganizationId && p.SoldOn < window.Month && p.LastServiceDay >= window.Month),
            window.Settings.VatPermille, cancellationToken)
    ];

    /// <summary>Part des abonnements gagnée dans le mois, hors taxe et hors frais de carte.</summary>
    public static long SubscriptionsEarned(MonthWindow window, IEnumerable<SaleGroup> month, IEnumerable<SaleGroup> running) =>
        month.Where(g => g.IsSpread).Sum(g => g.EarnedThrough(window.End))
        + running.Where(g => g.IsSpread).Sum(g => g.EarnedThrough(window.End) - g.EarnedThrough(window.Month.AddDays(-1)));

    /// <summary>Caisses du mois, avec leur validation et leur remise.</summary>
    public static async Task<List<AccountantTill>> TillsAsync(JanusDbContext db, int organizationId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var rows = await (
            from c in db.TillClosings.AsNoTracking()
            where c.OrganizationId == organizationId && c.ServiceDay >= @from && c.ServiceDay <= to
            join t in db.Terminals.AsNoTracking() on c.CounterId equals t.Id
            join r in db.TillReviews.AsNoTracking() on c.Id equals r.ClosingId into reviews
            from review in reviews.DefaultIfEmpty()
            join x in db.BankDepositTills.AsNoTracking() on c.Id equals x.ClosingId into links
            from link in links.DefaultIfEmpty()
            orderby c.ServiceDay, c.CounterCode, c.Id
            select new { Closing = c, t.Label, Review = review, Reference = link == null ? null : db.BankDeposits.Where(d => d.Id == link.DepositId).Select(d => d.Reference).Single() })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(r => TillOf(r.Closing, r.Label, r.Review, r.Reference))];
    }

    private static AccountantTill TillOf(TillClosing closing, string label, TillReview? review, string? reference)
    {
        var counted = review?.RecountedCashMillimes ?? closing.CountedCashMillimes;
        return new AccountantTill(
            TillEndpoints.ViewOf(closing), label,
            review is null ? null : new TillReviewView(review.RecountedCashMillimes, review.Note, review.ReviewedBy, review.ReviewedAt),
            counted - closing.ExpectedCashMillimes + closing.CountedCardMillimes - closing.ExpectedCardMillimes,
            Math.Max(0, counted - closing.FloatMillimes), reference);
    }

    /// <summary>
    /// Règlements qui appartiennent au mois : la ligne de banque est datée du mois, ou elle est plus ancienne et a été rapprochée après
    /// la fermeture du mois précédent.
    /// </summary>
    public static async Task<List<LedgerSettlement>> SettlementsAsync(JanusDbContext db, MonthWindow window, CancellationToken cancellationToken)
    {
        var closedAt = window.Closed?.ClosedAt ?? DateTimeOffset.MaxValue;
        var previousAt = window.Previous?.ClosedAt ?? DateTimeOffset.MaxValue;
        var rows = await (
            from m in db.BankMatches.AsNoTracking()
            where m.OrganizationId == window.OrganizationId && m.CancelledAt == null && m.MatchedAt <= closedAt
            join l in db.BankLines.AsNoTracking() on m.BankLineId equals l.Id
            where l.Day <= window.End && (l.Day >= window.Month || m.MatchedAt > previousAt)
            orderby l.Day, l.Id
            select new { l.Day, m.Kind, m.CardDay, l.Label, m.ExpectedMillimes, l.AmountMillimes, Deposit = db.BankDeposits.Where(d => d.Id == m.DepositId).Select(d => d.Reference).SingleOrDefault() })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(r => new LedgerSettlement(
            r.Day < window.Month ? window.Month : r.Day, r.Kind,
            r.Kind switch
            {
                BankMatchKinds.Deposit => $"Remise d'espèces {r.Deposit}",
                BankMatchKinds.Cards => string.Create(CultureInfo.InvariantCulture, $"Paiements par carte du {r.CardDay:dd/MM/yyyy}"),
                _ => r.Label
            }, r.ExpectedMillimes, r.AmountMillimes))];
    }

    /// <summary>Écritures du mois, calculées. Pour un mois fermé, les lignes enregistrées font foi.</summary>
    public static async Task<IReadOnlyList<LedgerLine>> BuildEntriesAsync(JanusDbContext db, MonthWindow window, CancellationToken cancellationToken)
    {
        var month = await MonthGroupsAsync(db, window, cancellationToken);
        var running = await RunningGroupsAsync(db, window, cancellationToken);
        var tills = await TillsAsync(db, window.OrganizationId, window.Month, window.End, cancellationToken);
        var days = month.GroupBy(g => g.Day < window.Month ? window.Month : g.Day).OrderBy(g => g.Key)
            .Select(g => new LedgerSalesDay(g.Key,
                g.Where(x => !x.ByCard).Sum(x => x.Amount * x.Count), g.Where(x => x.ByCard).Sum(x => x.Amount * x.Count),
                g.Where(x => x.IsSpread).Sum(x => x.Net), g.Where(x => !x.IsSpread).Sum(x => x.Net)))
            .ToList();
        var differences = tills.Where(t => t.Review is not null)
            .Select(t => new LedgerTillDifference(t.Closing.ServiceDay, t.Closing.CounterCode, t.DifferenceMillimes - t.Closing.CardDifferenceMillimes, t.Closing.CardDifferenceMillimes))
            .ToList();
        var input = new LedgerInput(window.Month, days, differences, await SettlementsAsync(db, window, cancellationToken), SubscriptionsEarned(window, month, running));
        return Ledger.Build(input, window.Settings);
    }

    /// <summary>
    /// Fige les écritures du mois. <paramref name="lastSaleId"/> est la dernière vente reçue : une vente reçue plus tard ira dans le mois
    /// suivant. L'appelant tient la transaction et a vérifié que le mois peut être fermé.
    /// </summary>
    public static async Task<AccountingMonth> CloseAsync(JanusDbContext db, MonthWindow window, long lastSaleId, string actor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var lines = await BuildEntriesAsync(db, window, cancellationToken);
        var closing = new AccountingMonth
        {
            OrganizationId = window.OrganizationId, Month = window.Month, SettingsVersion = window.Settings.Version, VatPermille = window.Settings.VatPermille, LastSaleId = lastSaleId,
            EntryCount = lines.Count, TotalMillimes = lines.Sum(l => l.DebitMillimes), EntriesHash = Ledger.Hash(window.Previous?.EntriesHash ?? SaleJournalFormat.GenesisHash, lines),
            ClosedBy = actor, ClosedAt = now
        };
        db.AccountingMonths.Add(closing);
        await db.SaveChangesAsync(cancellationToken);
        db.AccountingEntries.AddRange(lines.Select((l, i) => new AccountingEntry
        {
            OrganizationId = window.OrganizationId, MonthId = closing.Id, Number = i + 1, Day = l.Day, Journal = l.Journal, Account = l.Account, Label = l.Label,
            DebitMillimes = l.DebitMillimes, CreditMillimes = l.CreditMillimes
        }));
        await db.SaveChangesAsync(cancellationToken);
        return closing;
    }

    /// <summary>Ventes d'un guichet qu'aucune fermeture de caisse ne couvre encore.</summary>
    public static IQueryable<Sale> NotCovered(JanusDbContext db, IQueryable<Sale> sales) =>
        sales.Where(s => !db.TillClosings.Any(c => c.CounterId == s.CounterId && c.FirstSaleNumber <= s.SaleNumber && c.LastSaleNumber >= s.SaleNumber));

    /// <summary>Ce qui empêche de fermer le mois, dans l'ordre où le traiter.</summary>
    public static async Task<List<MonthBlocker>> BlockersAsync(JanusDbContext db, MonthWindow window, DateOnly today, CancellationToken cancellationToken)
    {
        var blockers = new List<MonthBlocker>();
        if (window.Closed is not null)
            return blockers;
        if (today <= window.End)
            blockers.Add(new("month_not_ended", window.End.DayNumber - today.DayNumber + 1));
        if (window.Previous is null)
        {
            var previous = window.Month.AddMonths(-1);
            var first = await FirstMonthAsync(db, window.OrganizationId, cancellationToken);
            if (first is { } start && start <= previous)
                blockers.Add(new("previous_month_open", 1));
        }
        var uncovered = await NotCovered(db, SalesOf(db, window)).LongCountAsync(cancellationToken);
        if (uncovered > 0)
            blockers.Add(new("sales_without_till", uncovered));
        var open = await db.TillOpenings.LongCountAsync(o => o.OrganizationId == window.OrganizationId && o.ServiceDay <= window.End && !db.TillClosings.Any(c => c.OpeningId == o.Id), cancellationToken);
        if (open > 0)
            blockers.Add(new("tills_open", open));
        var toReview = await db.TillClosings.LongCountAsync(c => c.OrganizationId == window.OrganizationId && c.ServiceDay <= window.End && !db.TillReviews.Any(r => r.ClosingId == c.Id), cancellationToken);
        if (toReview > 0)
            blockers.Add(new("tills_to_review", toReview));
        return blockers;
    }

    /// <summary>Présentation d'un mois.</summary>
    public static MonthItem ItemOf(DateOnly month, AccountingMonth? closed) =>
        new(CodeOf(month), closed is not null, closed?.ClosedAt, closed?.ClosedBy, closed?.EntryCount, closed?.TotalMillimes, closed?.EntriesHash);
}
