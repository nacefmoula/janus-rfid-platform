using Janus.Domain.Accounting;

namespace Janus.Domain.Tests;

/// <summary>Comptabilité (ADR-013) : partage au millime, étalement des titres, écritures équilibrées et empreintes chaînées.</summary>
public class AccountingRulesTests
{
    private static readonly DateOnly December = new(2026, 12, 1);
    private static readonly AccountingSettings Settings = AccountingRules.Defaults(1);

    [Fact]
    public void Split_AlwaysGivesBackTheTotal()
    {
        Assert.Equal([34, 33, 33], LargestRemainder.Split(100, [1, 1, 1]));
        Assert.Equal([0, 100, 0], LargestRemainder.Split(100, [0, 7, 0]));
        Assert.Equal([10, 90], LargestRemainder.Split(100, [1, 9]));
        for (var total = 0L; total < 500; total++)
            Assert.Equal(total, LargestRemainder.Split(total, [3, 7, 11, 1, 0, 5]).Sum());
    }

    [Fact]
    public void Split_KeepsBigAmountsExact()
    {
        long[] weights = [long.MaxValue / 3, long.MaxValue / 3, 1];
        Assert.Equal(AccountingRules.MaxMillimes, LargestRemainder.Split(AccountingRules.MaxMillimes, weights).Sum());
    }

    [Fact]
    public void Split_WithoutAnyWeight_LeavesTheAmountToTheCaller()
    {
        Assert.Equal([0, 0], LargestRemainder.Split(50, [0, 0]));
        Assert.Empty(LargestRemainder.Split(50, []));
        Assert.Throws<ArgumentOutOfRangeException>(() => LargestRemainder.Split(-1, [1]));
        Assert.Throws<ArgumentOutOfRangeException>(() => LargestRemainder.Split(1, [1, -1]));
    }

    [Fact]
    public void LineAllocation_KeepsTheTwoRevenuesApart()
    {
        // Mille passages de cartes sur la première ligne ne lui donnent rien de la recette des titres, scannés sur la seconde.
        Assert.Equal([100, 50], LineAllocation.Split(100, 50, [1000, 0], [0, 3]));
        Assert.Equal([75, 75], LineAllocation.Split(100, 50, [3, 1], [0, 9]));
        // Une recette sans trajet suit ceux de l'autre ; sans aucun trajet, elle reste à l'appelant.
        Assert.Equal([113, 37], LineAllocation.Split(100, 50, [3, 1], [0, 0]));
        Assert.Equal([0, 150], LineAllocation.Split(100, 50, [0, 0], [0, 9]));
        Assert.Equal([0, 0], LineAllocation.Split(100, 50, [0, 0], [0, 0]));
        Assert.Throws<ArgumentException>(() => LineAllocation.Split(1, 1, [1], [1, 2]));
    }

    [Fact]
    public void Spread_EarnsTheTitleDayAfterDay()
    {
        var first = new DateOnly(2026, 12, 20);
        var last = first.AddDays(29);
        Assert.Equal(0, RevenueSpread.EarnedThrough(60_000, first, last, first.AddDays(-1)));
        Assert.Equal(2_000, RevenueSpread.EarnedThrough(60_000, first, last, first));
        Assert.Equal(24_000, RevenueSpread.EarnedThrough(60_000, first, last, new DateOnly(2026, 12, 31)));
        Assert.Equal(60_000, RevenueSpread.EarnedThrough(60_000, first, last, last));
        Assert.Equal(36_000, RevenueSpread.EarnedBetween(60_000, first, last, new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31)));
    }

    [Theory]
    [InlineData(60_001, 30)]
    [InlineData(1, 365)]
    [InlineData(599_999, 7)]
    [InlineData(12_345, 1)]
    public void Spread_LosesNoMillimeAcrossMonths(long amount, int days)
    {
        var first = new DateOnly(2026, 11, 17);
        var last = first.AddDays(days - 1);
        var months = Enumerable.Range(0, 14).Select(i => new DateOnly(2026, 11, 1).AddMonths(i));
        Assert.Equal(amount, months.Sum(m => RevenueSpread.EarnedBetween(amount, first, last, m, AccountingRules.EndOf(m))));
    }

    [Fact]
    public void Spread_RefusesNonsense()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RevenueSpread.EarnedThrough(-1, December, December, December));
        Assert.Throws<ArgumentOutOfRangeException>(() => RevenueSpread.EarnedThrough(1, December, December.AddDays(-1), December));
        Assert.Throws<ArgumentOutOfRangeException>(() => RevenueSpread.WithoutVat(1, -1));
    }

    [Theory]
    [InlineData(107_000, 70, 100_000)]
    [InlineData(60_000, 70, 56_074)]
    [InlineData(60_000, 0, 60_000)]
    [InlineData(0, 70, 0)]
    public void Vat_IsTheDifferenceSoRoundingLosesNothing(long amount, int permille, long net) =>
        Assert.Equal(net, RevenueSpread.WithoutVat(amount, permille));

    [Fact]
    public void Ledger_IsBalancedForEveryOperation()
    {
        var lines = Ledger.Build(FullMonth(), Settings);
        Assert.Equal(lines.Sum(l => l.DebitMillimes), lines.Sum(l => l.CreditMillimes));
        Assert.All(lines, l => Assert.True(l.DebitMillimes >= 0 && l.CreditMillimes >= 0 && l.DebitMillimes + l.CreditMillimes > 0));
        Assert.Equal(lines.OrderBy(l => l.Day).Select(l => l.Day), lines.Select(l => l.Day));
        Assert.All(lines, l => Assert.True(l.Label.Length <= AccountingEntry.LabelMaxLength));
    }

    [Fact]
    public void Ledger_SettlesWaitingAccountsAndSendsDifferencesToTheirOwn()
    {
        var lines = Ledger.Build(FullMonth(), Settings);
        long Balance(string account) => lines.Where(l => l.Account == account).Sum(l => l.DebitMillimes - l.CreditMillimes);

        // Espèces : 100 vendus, 20 manquants, 80 remis. Carte : 50 vendus, 50 réglés moins 1 de commission.
        Assert.Equal(0, Balance(Settings.CashAccount));
        Assert.Equal(0, Balance(Settings.CardAccount));
        Assert.Equal(80_000 + 49_000 - 12_500, Balance(Settings.BankAccount));
        Assert.Equal(20_000 + 1_000 + 12_500, Balance(Settings.DifferenceAccount));
        Assert.Equal(-(135_000 - 40_000), Balance(Settings.DeferredAccount));
        Assert.Equal(-(5_000 + 40_000), Balance(Settings.SalesAccount));
        Assert.Equal(-10_000, Balance(Settings.VatAccount));
    }

    [Fact]
    public void Ledger_OfAnEmptyMonth_IsEmpty() => Assert.Empty(Ledger.Build(new LedgerInput(December, [], [], [], 0), Settings));

    [Fact]
    public void LedgerHash_ChangesWithAnyLineAndWithThePreviousMonth()
    {
        var lines = Ledger.Build(FullMonth(), Settings);
        var hash = Ledger.Hash("", lines);
        Assert.Equal(64, hash.Length);
        Assert.Equal(hash, Ledger.Hash("", [.. lines]));
        Assert.NotEqual(hash, Ledger.Hash("0", lines));
        Assert.NotEqual(hash, Ledger.Hash("", lines.Skip(1)));
        Assert.NotEqual(hash, Ledger.Hash("", lines.Select((l, i) => i == 0 ? l with { DebitMillimes = l.DebitMillimes + 1 } : l)));
        Assert.NotEqual(hash, Ledger.Hash("", lines.Select((l, i) => i == 0 ? l with { Label = l.Label + "." } : l)));
    }

    [Theory]
    [InlineData("541", true)]
    [InlineData("4367", true)]
    [InlineData("1", false)]
    [InlineData("1234567890123", false)]
    [InlineData("54A", false)]
    [InlineData("٥٤١", false)]
    [InlineData("541\n", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Account_IsMadeOfDigitsOnly(string? account, bool valid) => Assert.Equal(valid, AccountingRules.IsAccount(account));

    [Theory]
    [InlineData("2026-12", true)]
    [InlineData("2026-13", false)]
    [InlineData("2026-1", false)]
    [InlineData("12-2026", false)]
    [InlineData(null, false)]
    public void Month_IsReadStrictly(string? text, bool valid) => Assert.Equal(valid, AccountingRules.TryParseMonth(text, out _));

    [Fact]
    public void ProposedSettings_AreValid()
    {
        string[] accounts = [Settings.CashAccount, Settings.BankAccount, Settings.CardAccount, Settings.SalesAccount, Settings.DeferredAccount, Settings.VatAccount, Settings.DifferenceAccount];
        Assert.All(accounts, a => Assert.True(AccountingRules.IsAccount(a)));
        Assert.Distinct(accounts);
        Assert.InRange(Settings.VatPermille, 0, AccountingRules.MaxVatPermille);
        Assert.Equal(new DateOnly(2028, 2, 29), AccountingRules.EndOf(new DateOnly(2028, 2, 1)));
    }

    private static LedgerInput FullMonth() => new(
        December,
        [new(December, 100_000, 50_000, 135_000, 5_000)],
        [new(December.AddDays(1), "GUICHET-1", -20_000, 0)],
        [
            new(December.AddDays(2), BankMatchKinds.Deposit, new string('R', 200), 80_000, 80_000),
            new(December.AddDays(3), BankMatchKinds.Cards, "Cartes bancaires", 50_000, 49_000),
            new(December.AddDays(4), BankMatchKinds.Other, "Frais de tenue de compte", 0, -12_500)
        ],
        40_000);
}
