using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Janus.Domain.Accounting;

/// <summary>Journaux comptables.</summary>
public static class LedgerJournals
{
    /// <summary>Ventes.</summary>
    public const string Sales = "VT";
    /// <summary>Banque.</summary>
    public const string Bank = "BQ";
    /// <summary>Opérations diverses : écarts de caisse et part gagnée du mois.</summary>
    public const string Miscellaneous = "OD";
    /// <summary>Tous les journaux.</summary>
    public static IReadOnlyList<string> All { get; } = [Sales, Bank, Miscellaneous];
}

/// <summary>Une ligne d'écriture : un compte, un débit ou un crédit.</summary>
public sealed record LedgerLine(DateOnly Day, string Journal, string Account, string Label, long DebitMillimes, long CreditMillimes);

/// <summary>Ventes d'une journée. Les montants sont taxe comprise, sauf les parts hors taxe.</summary>
/// <param name="Day">Journée de service.</param>
/// <param name="CashMillimes">Encaissé en espèces.</param>
/// <param name="CardMillimes">Encaissé par carte bancaire.</param>
/// <param name="SubscriptionNetMillimes">Abonnements, hors taxe.</param>
/// <param name="FeeNetMillimes">Frais de carte, hors taxe : gagnés tout de suite.</param>
public sealed record LedgerSalesDay(DateOnly Day, long CashMillimes, long CardMillimes, long SubscriptionNetMillimes, long FeeNetMillimes);

/// <summary>Écart d'une caisse : compté moins attendu, espèces et carte.</summary>
public sealed record LedgerTillDifference(DateOnly Day, string CounterCode, long CashMillimes, long CardMillimes);

/// <summary>Règlement rapproché : ce que la banque a crédité et ce qui était attendu.</summary>
public sealed record LedgerSettlement(DateOnly Day, string Kind, string Label, long ExpectedMillimes, long ReceivedMillimes);

/// <summary>Tout ce qui fait les écritures d'un mois.</summary>
/// <param name="Month">Premier jour du mois.</param>
/// <param name="Sales">Ventes par journée.</param>
/// <param name="Differences">Écarts des caisses validées.</param>
/// <param name="Settlements">Règlements rapprochés.</param>
/// <param name="EarnedNetMillimes">Part gagnée dans le mois sur les abonnements, hors taxe.</param>
public sealed record LedgerInput(
    DateOnly Month,
    IReadOnlyList<LedgerSalesDay> Sales,
    IReadOnlyList<LedgerTillDifference> Differences,
    IReadOnlyList<LedgerSettlement> Settlements,
    long EarnedNetMillimes);

/// <summary>
/// Écritures d'un mois, calculées à partir des ventes signées, des caisses et de la banque. Chaque opération est équilibrée par
/// construction : le total des débits est toujours égal à celui des crédits.
/// </summary>
public static class Ledger
{
    /// <summary>Écritures dans l'ordre des dates, puis des journaux.</summary>
    public static IReadOnlyList<LedgerLine> Build(LedgerInput input, AccountingSettings settings)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(settings);
        var lines = new List<LedgerLine>();
        foreach (var day in input.Sales)
            AddSales(lines, day, settings);
        foreach (var difference in input.Differences)
            AddDifference(lines, difference, settings);
        foreach (var settlement in input.Settlements)
            AddSettlement(lines, settlement, settings);
        Add(lines, AccountingRules.EndOf(input.Month), LedgerJournals.Miscellaneous, "Voyages rendus dans le mois", settings.DeferredAccount, settings.SalesAccount, input.EarnedNetMillimes);
        return [.. lines.OrderBy(l => l.Day).ThenBy(l => Array.IndexOf([.. LedgerJournals.All], l.Journal))];
    }

    /// <summary>
    /// Empreinte des écritures d'un mois, chaînée avec celle du mois fermé précédent : changer un ancien mois change tous les suivants.
    /// </summary>
    public static string Hash(string previousHash, IEnumerable<LedgerLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var text = new StringBuilder("JANUS-LEDGER/1\n").Append(previousHash).Append('\n');
        foreach (var l in lines)
            text.Append(CultureInfo.InvariantCulture, $"{l.Day:yyyy-MM-dd}|{l.Journal}|{l.Account}|{l.DebitMillimes}|{l.CreditMillimes}|{l.Label}\n");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    private static void AddSales(List<LedgerLine> lines, LedgerSalesDay day, AccountingSettings s)
    {
        var total = day.CashMillimes + day.CardMillimes;
        var label = string.Create(CultureInfo.InvariantCulture, $"Ventes du {day.Day:dd/MM/yyyy}");
        Debit(lines, day.Day, LedgerJournals.Sales, s.CashAccount, label + ", espèces", day.CashMillimes);
        Debit(lines, day.Day, LedgerJournals.Sales, s.CardAccount, label + ", carte bancaire", day.CardMillimes);
        Credit(lines, day.Day, LedgerJournals.Sales, s.DeferredAccount, label + ", abonnements", day.SubscriptionNetMillimes);
        Credit(lines, day.Day, LedgerJournals.Sales, s.SalesAccount, label + ", frais de carte", day.FeeNetMillimes);
        Credit(lines, day.Day, LedgerJournals.Sales, s.VatAccount, label + ", TVA", total - day.SubscriptionNetMillimes - day.FeeNetMillimes);
    }

    private static void AddDifference(List<LedgerLine> lines, LedgerTillDifference d, AccountingSettings s)
    {
        AddSigned(lines, d.Day, $"Écart de caisse {d.CounterCode}, espèces", s.CashAccount, s.DifferenceAccount, d.CashMillimes);
        AddSigned(lines, d.Day, $"Écart de caisse {d.CounterCode}, carte bancaire", s.CardAccount, s.DifferenceAccount, d.CardMillimes);
    }

    private static void AddSettlement(List<LedgerLine> lines, LedgerSettlement x, AccountingSettings s)
    {
        if (x.Kind == BankMatchKinds.Other)
        {
            AddSigned(lines, x.Day, x.Label, s.BankAccount, s.DifferenceAccount, x.ReceivedMillimes, LedgerJournals.Bank);
            return;
        }
        var source = x.Kind == BankMatchKinds.Deposit ? s.CashAccount : s.CardAccount;
        AddSigned(lines, x.Day, x.Label, s.BankAccount, source, x.ReceivedMillimes, LedgerJournals.Bank);
        // Ce que la banque a retenu ou ajouté : le compte d'attente est soldé, la différence passe en frais.
        AddSigned(lines, x.Day, x.Label + ", différence", source, s.DifferenceAccount, x.ReceivedMillimes - x.ExpectedMillimes, LedgerJournals.Bank);
    }

    /// <summary>Un montant positif débite le premier compte et crédite le second ; un montant négatif fait l'inverse.</summary>
    private static void AddSigned(List<LedgerLine> lines, DateOnly day, string label, string account, string counterpart, long amount, string journal = LedgerJournals.Miscellaneous)
    {
        if (amount >= 0)
            Add(lines, day, journal, label, account, counterpart, amount);
        else
            Add(lines, day, journal, label, counterpart, account, -amount);
    }

    private static void Add(List<LedgerLine> lines, DateOnly day, string journal, string label, string debit, string credit, long amount)
    {
        Debit(lines, day, journal, debit, label, amount);
        Credit(lines, day, journal, credit, label, amount);
    }

    private static void Debit(List<LedgerLine> lines, DateOnly day, string journal, string account, string label, long amount)
    {
        if (amount != 0)
            lines.Add(new LedgerLine(day, journal, account, Trim(label), amount, 0));
    }

    private static void Credit(List<LedgerLine> lines, DateOnly day, string journal, string account, string label, long amount)
    {
        if (amount != 0)
            lines.Add(new LedgerLine(day, journal, account, Trim(label), 0, amount));
    }

    private static string Trim(string label) => label.Length <= AccountingEntry.LabelMaxLength ? label : label[..AccountingEntry.LabelMaxLength];
}
