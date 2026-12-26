using System.Globalization;
using System.Security.Cryptography;
using Janus.Api.Features.Accounting;
using Janus.Api.Features.Simulator;
using Janus.Api.Infrastructure.Persistence;
using Janus.Domain.Accounting;
using Janus.Domain.Cards;
using Janus.Domain.EdgeSync;
using Janus.Domain.Field;
using Janus.Domain.Sales;
using Janus.Domain.Subscriptions;
using Janus.Domain.Terminals;
using Janus.Domain.Tills;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Demo;

/// <summary>
/// Caisses, banque, mois fermés et contrôles de la démonstration, calculés à partir des ventes déjà écrites. Le dernier mois terminé
/// reste à fermer et les derniers jours restent à rapprocher : le comptable a de quoi faire.
/// </summary>
internal sealed class DemoBackOffice(JanusDbContext db, int organizationId, IReadOnlyList<int> counters, ServiceDayClock clock, DateTimeOffset now)
{
    private const long Float = 100_000;
    private const double CardShare = 0.22;
    private static readonly long[] Gaps = [-20_000, -5_000, -10_000, 5_000, -1_000, 2_000, -40_000];

    private readonly DemoDice _dice = new(4_367_636);
    private readonly DateOnly _today = clock.ServiceDayOf(now);

    private sealed record Row(long Id, int CounterId, string CounterCode, long SaleNumber, DateOnly ServiceDay, int Amount);

    /// <summary>Écrit tout dans la transaction de l'appelant.</summary>
    public async Task WriteAsync()
    {
        var sales = await db.Sales.AsNoTracking().Where(s => s.OrganizationId == organizationId && counters.Contains(s.CounterId)).OrderBy(s => s.Id)
            .Select(s => new Row(s.Id, s.CounterId, s.CounterCode, s.SaleNumber, s.ServiceDay, s.AmountMillimes)).ToListAsync();
        var (closings, reviewed) = await TillsAsync(sales);
        await BankAsync(closings, reviewed);
        await MonthsAsync(sales);
        await FieldAsync();
        await CardsAsync();
        await SoftwareAsync();
        db.ChangeTracker.Clear();
    }

    private DateTimeOffset At(DateOnly day, double hour) => clock.StartOf(day).AddHours(hour - clock.EndTime.TotalHours).ToUniversalTime();

    private async Task<(List<TillClosing> Closings, List<TillClosing> Reviewed)> TillsAsync(List<Row> sales)
    {
        var byCard = sales.Where(s => s.Amount > 0 && _dice.Next() < CardShare).Select(s => s.Id).ToHashSet();
        db.SalePayments.AddRange(sales.Where(s => byCard.Contains(s.Id)).Select(s => new SalePayment
        {
            OrganizationId = organizationId, CounterId = s.CounterId, SaleNumber = s.SaleNumber, Method = PaymentMethods.BankCard, RecordedBy = DemoActivitySeeder.Actor, RecordedAt = At(s.ServiceDay, 18)
        }));
        var days = sales.GroupBy(s => (s.CounterId, s.ServiceDay)).OrderBy(g => g.Key.ServiceDay).ThenBy(g => g.Key.CounterId).Select(g => (g.Key, Sales: g.ToList())).ToList();
        var openings = days.Select(d => new TillOpening
        {
            OrganizationId = organizationId, CounterId = d.Key.CounterId, RequestId = Guid.CreateVersion7(), ServiceDay = d.Key.ServiceDay, FloatMillimes = Float,
            OpenedBy = DemoActivitySeeder.Actor, OpenedAt = At(d.Key.ServiceDay, 6.8)
        }).ToList();
        db.TillOpenings.AddRange(openings);
        await db.SaveChangesAsync();

        var closings = new List<TillClosing>();
        var covered = counters.ToDictionary(c => c, _ => 0L);
        for (var i = 0; i < days.Count; i++)
        {
            var (key, own) = days[i];
            // Les caisses du jour sont encore ouvertes.
            if (key.ServiceDay >= _today)
                continue;
            var card = own.Where(s => byCard.Contains(s.Id)).Sum(s => (long)s.Amount);
            var expected = Float + own.Sum(s => (long)s.Amount) - card;
            var gap = _dice.Next() < 0.035 ? Gaps[_dice.Next(Gaps.Length)] : 0;
            var counted = Math.Max(0, expected + gap);
            CashCount.TryRead(Pieces(counted), out _, out var text);
            closings.Add(new TillClosing
            {
                OrganizationId = organizationId, CounterId = key.CounterId, CounterCode = own[0].CounterCode, OpeningId = openings[i].Id, RequestId = Guid.CreateVersion7(), ServiceDay = key.ServiceDay,
                FirstSaleNumber = covered[key.CounterId] + 1, LastSaleNumber = own.Max(s => s.SaleNumber), SaleCount = own.Count, FloatMillimes = Float, ExpectedCashMillimes = expected,
                ExpectedCardMillimes = card, CountedCashMillimes = counted, CountedCardMillimes = card, Denominations = text, Note = gap == 0 ? null : "Rendu de monnaie à revoir",
                ClosedBy = DemoActivitySeeder.Actor, ClosedAt = At(key.ServiceDay, 19.4)
            });
            covered[key.CounterId] = own.Max(s => s.SaleNumber);
        }
        db.TillClosings.AddRange(closings);
        await db.SaveChangesAsync();
        // Le comptable a validé jusqu'à avant-hier, sauf la dernière caisse qui a un écart.
        var waiting = closings.FindLast(c => c.ServiceDay < _today.AddDays(-1) && c.ServiceDay >= AccountingStore.MonthOf(_today) && c.CountedCashMillimes != c.ExpectedCashMillimes);
        var reviewed = closings.Where(c => c.ServiceDay < _today.AddDays(-1) && c != waiting).ToList();
        db.TillReviews.AddRange(reviewed.Select(c => new TillReview
        {
            OrganizationId = organizationId, ClosingId = c.Id, Note = c.CountedCashMillimes == c.ExpectedCashMillimes ? null : "Écart confirmé après recomptage",
            ReviewedBy = DemoActivitySeeder.Actor, ReviewedAt = At(c.ServiceDay.AddDays(1), 9)
        }));
        await db.SaveChangesAsync();
        return (closings, reviewed);
    }

    /// <summary>Billets et pièces d'un montant, des plus grands aux plus petits.</summary>
    private static Dictionary<int, int> Pieces(long amount)
    {
        var pieces = new Dictionary<int, int>();
        foreach (var value in CashCount.Denominations)
        {
            if (amount / value is var count and > 0)
                pieces[value] = (int)count;
            amount %= value;
        }
        return pieces;
    }

    private async Task BankAsync(List<TillClosing> closings, List<TillClosing> reviewed)
    {
        var settled = new List<(BankLine Line, string Kind, BankDeposit? Deposit, DateOnly? CardDay, long Expected, string? Note)>();
        foreach (var day in closings.Where(c => c.ServiceDay < _today.AddDays(-1)).GroupBy(t => t.ServiceDay).OrderBy(g => g.Key))
        {
            var cash = day.Where(reviewed.Contains).Sum(t => Math.Max(0, t.CountedCashMillimes - t.FloatMillimes));
            if (cash > 0)
            {
                var deposit = new BankDeposit
                {
                    OrganizationId = organizationId, RequestId = Guid.CreateVersion7(), Reference = Reference("REM", day.Key), Day = day.Key.AddDays(1), AmountMillimes = cash,
                    CreatedBy = DemoActivitySeeder.Actor, CreatedAt = At(day.Key.AddDays(1), 10)
                };
                db.BankDeposits.Add(deposit);
                await db.SaveChangesAsync();
                db.BankDepositTills.AddRange(day.Where(reviewed.Contains).Select(t => new BankDepositTill { ClosingId = t.Id, DepositId = deposit.Id, OrganizationId = organizationId }));
                var refused = cash > 50_000 && _dice.Next() < 0.02;
                settled.Add((Line(WorkingDay(day.Key.AddDays(2)), "VERSEMENT ESPECES", Reference("VRS", day.Key), cash - (refused ? 50_000 : 0)), BankMatchKinds.Deposit, deposit, null, cash,
                    refused ? "Un billet de 50 DT refusé par la banque" : null));
            }
            var card = day.Sum(t => t.CountedCardMillimes);
            if (card > 0)
                settled.Add((Line(WorkingDay(day.Key.AddDays(1)), "REGLEMENT CARTES", Reference("CB", day.Key), card), BankMatchKinds.Cards, null, day.Key, card, null));
        }
        foreach (var month in closings.Select(t => AccountingStore.MonthOf(t.ServiceDay)).Distinct())
        {
            var end = WorkingDay(month.AddDays(19));
            settled.Add((Line(end, "FRAIS DE TENUE DE COMPTE", Reference("FRS", end), -12_500), BankMatchKinds.Other, null, null, -12_500, "Frais du mois"));
        }

        var known = settled.Where(s => s.Line.Day <= _today).OrderBy(s => s.Line.Day).ToList();
        db.BankLines.AddRange(known.Select(s => s.Line));
        await db.SaveChangesAsync();
        // Les derniers jours restent à rapprocher.
        db.BankMatches.AddRange(known.Where(s => s.Line.Day < _today.AddDays(-4)).Select(s => new BankMatch
        {
            OrganizationId = organizationId, BankLineId = s.Line.Id, Kind = s.Kind, DepositId = s.Deposit?.Id, CardDay = s.CardDay, ExpectedMillimes = s.Expected, Note = s.Note,
            MatchedBy = DemoActivitySeeder.Actor, MatchedAt = At(s.Line.Day.AddDays(1), 11)
        }));
        await db.SaveChangesAsync();
    }

    private BankLine Line(DateOnly day, string label, string reference, long amount) => new()
    {
        OrganizationId = organizationId, Day = day, Label = label, Reference = reference, AmountMillimes = amount, ImportedBy = DemoActivitySeeder.Actor, ImportedAt = At(day.AddDays(1), 8)
    };

    private static string Reference(string prefix, DateOnly day) => string.Create(CultureInfo.InvariantCulture, $"{prefix}-{day:yyyyMMdd}");

    private static DateOnly WorkingDay(DateOnly day) => day.DayOfWeek switch { DayOfWeek.Saturday => day.AddDays(2), DayOfWeek.Sunday => day.AddDays(1), _ => day };

    private async Task MonthsAsync(List<Row> sales)
    {
        // Le mois en cours et le dernier mois terminé restent ouverts.
        var current = AccountingStore.MonthOf(_today);
        foreach (var month in sales.Select(s => AccountingStore.MonthOf(s.ServiceDay)).Distinct().Order().Where(m => m < current.AddMonths(-1)))
        {
            var window = await AccountingStore.WindowAsync(db, organizationId, month, CancellationToken.None);
            await AccountingStore.CloseAsync(db, window, sales.Where(s => s.ServiceDay <= window.End).Max(s => s.Id), DemoActivitySeeder.Actor, At(month.AddMonths(1).AddDays(4), 10), CancellationToken.None);
            db.ChangeTracker.Clear();
        }
    }

    /// <summary>Un message du responsable. Les contrôles de cartes, eux, se font avec le compte du contrôleur : aucun n'est inventé.</summary>
    private async Task FieldAsync()
    {
        db.FieldMessages.Add(new FieldMessage
        {
            OrganizationId = organizationId, Text = "Contrôle renforcé demain matin sur le TGM, entre Tunis Marine et La Marsa.", CreatedBy = DemoActivitySeeder.Actor, CreatedAt = now.AddHours(-3)
        });
        await db.SaveChangesAsync();
    }

    /// <summary>Le dernier envoi de chaque équipement : il annonce la version du logiciel de démonstration.</summary>
    private async Task SoftwareAsync()
    {
        var equipment = await db.Terminals.AsNoTracking().Where(t => t.OrganizationId == organizationId && t.Status == TerminalStatus.Active).Select(t => new { t.Id, t.Code, t.EquipmentType }).ToListAsync();
        foreach (var item in equipment)
        {
            var id = Guid.CreateVersion7();
            var hash = Convert.ToHexString(SHA256.HashData(id.ToByteArray()));
            var sentAt = now.AddMinutes(-1 - _dice.Next(9));
            if (item.EquipmentType == EquipmentTypes.Counter)
                db.SaleBatches.Add(new SaleBatch { OrganizationId = organizationId, CounterId = item.Id, BatchId = id, ContentHash = hash, SaleCount = 1, ResultsJson = "[]", ReceivedAt = sentAt, SoftwareVersion = DevelopmentTerminalSimulator.SoftwareVersion });
            else
                db.EdgeBatches.Add(new EdgeBatch { OrganizationId = organizationId, TerminalId = item.Code, BatchId = id, ContentHash = hash, EventCount = 1, ResultsJson = "[]", ReceivedAt = sentAt, SoftwareVersion = DevelopmentTerminalSimulator.SoftwareVersion });
        }
        await db.SaveChangesAsync();
    }

    /// <summary>Une carte bloquée puis rendue à son client : le journal montre les deux décisions et leur motif.</summary>
    private async Task CardsAsync()
    {
        var card = await db.Cards.AsNoTracking().Where(c => c.OrganizationId == organizationId && db.CardHolders.Any(h => h.CardId == c.Id)).OrderByDescending(c => c.Id).FirstOrDefaultAsync();
        if (card is null)
            return;
        CardAuditLog Change(CardStatus before, CardStatus after, string reason, double hoursAgo) => new()
        {
            OrganizationId = organizationId, CardUid = card.Uid, Action = "ADMIN_CARD_UPDATED", PreviousBalanceMillimes = card.BalanceMillimes, NewBalanceMillimes = card.BalanceMillimes,
            PreviousStatus = before.ToString(), NewStatus = after.ToString(), Reason = reason, Actor = DemoActivitySeeder.Actor, CreatedAt = now.AddHours(-hoursAgo)
        };
        db.CardAuditLogs.AddRange(
            Change(CardStatus.Active, CardStatus.Revoked, "Le client ne retrouve plus sa carte", 5),
            Change(CardStatus.Revoked, CardStatus.Active, "Carte retrouvée, présentée au guichet", 2));
        await db.SaveChangesAsync();
    }
}
